import { execFileSync } from "child_process";
import { createHash } from "crypto";
import { existsSync } from "fs";
import { mkdir, mkdtemp, readFile, rm, writeFile } from "fs/promises";
import * as http from "http";
import type { AddressInfo } from "net";
import { tmpdir } from "os";
import { join } from "path";
import { afterEach, expect, it, vi } from "vitest";
import { downloadAndExtractPackage } from "../../src/package-manger/npm-package-download.js";
import type { NpmPackageVersion } from "../../src/package-manger/npm-registry.js";

const tarballUrl = "https://registry.example.com/npm.tgz";
const manifest: NpmPackageVersion = {
  name: "npm",
  version: "1.0.0",
  dist: {
    shasum: "abc",
    tarball: tarballUrl,
  },
};

afterEach(() => {
  vi.unstubAllGlobals();
});

it("extracts a package and hashes the entire downloaded tarball", async () => {
  const root = await mkdtemp(join(tmpdir(), "tsp-pm-download-"));
  try {
    const source = join(root, "package");
    const dest = join(root, "extracted");
    const archive = join(root, "package.tgz");
    await mkdir(source);
    await mkdir(dest);
    await writeFile(join(source, "package.json"), '{"name":"example"}');
    execFileSync("tar", ["-czf", archive, "-C", root, "package"]);

    const bytes = Buffer.concat([await readFile(archive), Buffer.alloc(256 * 1024)]);
    let offset = 0;
    const body = new ReadableStream<Uint8Array>({
      pull(controller) {
        if (offset === bytes.length) {
          controller.close();
        } else {
          const end = Math.min(offset + 1024, bytes.length);
          controller.enqueue(bytes.subarray(offset, end));
          offset = end;
        }
      },
    });
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(body)));

    const expectedHash = {
      algorithm: "sha256",
      value: createHash("sha256").update(bytes).digest("hex"),
    };
    const result = await downloadAndExtractPackage(manifest, dest, expectedHash);

    expect(await readFile(join(dest, "package.json"), "utf8")).toBe('{"name":"example"}');
    expect(result).toEqual({ dest, hash: expectedHash });
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

it("reports tarball network failures", async () => {
  vi.stubGlobal("fetch", vi.fn().mockRejectedValue(new Error("network unavailable")));

  await expect(downloadAndExtractPackage(manifest, "/tmp/test")).rejects.toThrow(
    `Request to ${tarballUrl} failed: network unavailable`,
  );
});

it("reports unsuccessful tarball responses", async () => {
  vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: false, status: 503 }));

  await expect(downloadAndExtractPackage(manifest, "/tmp/test")).rejects.toThrow(
    `Request to ${tarballUrl} failed with status 503.`,
  );
});

it("reports empty tarball responses", async () => {
  vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: true, body: null }));

  await expect(downloadAndExtractPackage(manifest, "/tmp/test")).rejects.toThrow(
    `Request to ${tarballUrl} returned an empty response.`,
  );
});

it("reports tarball response stream failures", async () => {
  const body = new ReadableStream<Uint8Array>({
    pull(controller) {
      controller.error(new Error("connection interrupted"));
    },
  });
  vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(body)));

  await expect(downloadAndExtractPackage(manifest, "/tmp")).rejects.toThrow(
    `Failed to download package from ${tarballUrl}: connection interrupted`,
  );
});

it("rejects tarballs that do not match the expected hash before extracting them", async () => {
  const root = await mkdtemp(join(tmpdir(), "tsp-pm-download-"));
  try {
    const archive = join(root, "package.tgz");
    await mkdir(join(root, "package"));
    await writeFile(join(root, "package", "package.json"), "{}");
    execFileSync("tar", ["-czf", archive, "-C", root, "package"]);
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(await readFile(archive))));
    const dest = join(root, "extracted");

    await expect(
      downloadAndExtractPackage(manifest, dest, { algorithm: "sha512", value: "abc" }),
    ).rejects.toThrow(`Mismatch hash for ${tarballUrl}. (sha512)`);
    expect(existsSync(dest)).toBe(false);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

it("rejects oversized compressed tarballs and cancels the response", async () => {
  const chunk = new Uint8Array(1024 * 1024);
  let chunks = 0;
  const cancel = vi.fn();
  const body = new ReadableStream<Uint8Array>({
    pull(controller) {
      if (chunks++ === 70) {
        controller.close();
      } else {
        controller.enqueue(chunk);
      }
    },
    cancel,
  });
  vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(body)));

  await expect(downloadAndExtractPackage(manifest, "/tmp/test")).rejects.toThrow(
    "Compressed tarball exceeds the maximum size",
  );
  expect(cancel).toHaveBeenCalledOnce();
});

it("reports invalid tarball streams", async () => {
  const server = http.createServer((_req, res) => {
    res.writeHead(200);
    res.end();
  });
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
  const { port } = server.address() as AddressInfo;
  const url = `http://127.0.0.1:${port}/npm.tgz`;
  const invalidManifest: NpmPackageVersion = {
    ...manifest,
    dist: { ...manifest.dist, tarball: url },
  };

  try {
    await expect(downloadAndExtractPackage(invalidManifest, "/tmp")).rejects.toThrow(
      `Failed to extract package from ${url}`,
    );
  } finally {
    await new Promise<void>((resolve, reject) =>
      server.close((error) => (error ? reject(error) : resolve())),
    );
  }
});
