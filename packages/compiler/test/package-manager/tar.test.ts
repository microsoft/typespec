// cspell:ignore ustar
import { execFileSync } from "child_process";
import { lstat, mkdir, mkdtemp, readdir, readFile, rm, stat, writeFile } from "fs/promises";
import { tmpdir } from "os";
import { join } from "path";
import { afterEach, beforeEach, expect, it } from "vitest";
import { gzipSync } from "zlib";
import { extractTarball, readTarEntries } from "../../src/package-manger/tar.js";

let root: string;
beforeEach(async () => {
  root = await mkdtemp(join(tmpdir(), "tsp-tar-test-"));
});
afterEach(async () => {
  await rm(root, { recursive: true, force: true });
});

it("extracts an archive created by the system tar with long paths and executable files", async () => {
  const longDir = join("package", "a".repeat(60), "b".repeat(60));
  await mkdir(join(root, "src", longDir), { recursive: true });
  await writeFile(join(root, "src", "package", "package.json"), `{"name":"pkg"}`);
  await writeFile(join(root, "src", longDir, "file-with-a-long-name.js"), "long");
  await writeFile(join(root, "src", "package", "bin.js"), "bin", { mode: 0o755 });
  const tgz = join(root, "pkg.tgz");
  execFileSync("tar", ["-czf", tgz, "-C", join(root, "src"), "package"]);

  const dest = join(root, "out");
  await extractTarball(await readFile(tgz), dest, { strip: 1 });

  expect(await readFile(join(dest, "package.json"), "utf8")).toBe(`{"name":"pkg"}`);
  expect(
    await readFile(join(dest, "a".repeat(60), "b".repeat(60), "file-with-a-long-name.js"), "utf8"),
  ).toBe("long");
  if (process.platform !== "win32") {
    expect((await stat(join(dest, "bin.js"))).mode & 0o111).not.toBe(0);
  }
});

it.each(["package/../../evil.txt", "/tmp/evil.txt", "package\\..\\..\\evil.txt", "C:evil.txt"])(
  "rejects entries that would escape the destination: %s",
  async (path) => {
    const tarball = gzipSync(Buffer.concat([tarEntry(path, "evil"), Buffer.alloc(1024)]));

    await expect(extractTarball(tarball, join(root, "out"), { strip: 1 })).rejects.toThrow(
      `Tar entry "${path}" points outside the extraction directory.`,
    );
    expect(await readdir(root)).toEqual(["out"]);
  },
);

it("ignores symlinks and hardlinks so later entries cannot be written through them", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("package/link", "", { type: "2", linkname: root }),
      tarEntry("package/hardlink", "", { type: "1", linkname: "package/../../secret" }),
      tarEntry("package/link/evil.txt", "evil"),
      Buffer.alloc(1024),
    ]),
  );
  const dest = join(root, "out");

  await extractTarball(tarball, dest, { strip: 1 });

  expect(await readdir(root)).toEqual(["out"]);
  expect(await readdir(dest)).toEqual(["link"]);
  expect((await lstat(join(dest, "link"))).isDirectory()).toBe(true);
});

it("ignores PAX global headers", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("global", paxRecord("path", "package/from-global.txt"), { type: "g" }),
      tarEntry("package/ok.txt", "ok"),
      Buffer.alloc(1024),
    ]),
  );
  const dest = join(root, "out");

  await extractTarball(tarball, dest, { strip: 1 });

  expect(await readdir(dest)).toEqual(["ok.txt"]);
});

it("applies byte-counted PAX paths and resets overrides for the next entry", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("pax", paxRecord("path", "package/renamed-雪.txt"), { type: "x" }),
      tarEntry("package/original.txt", "first"),
      tarEntry("package/next.txt", "second"),
      Buffer.alloc(1024),
    ]),
  );
  const dest = join(root, "out");

  await extractTarball(tarball, dest, { strip: 1 });

  expect(await readdir(dest)).toEqual(["next.txt", "renamed-雪.txt"]);
  expect(await readFile(join(dest, "renamed-雪.txt"), "utf8")).toBe("first");
  expect(await readFile(join(dest, "next.txt"), "utf8")).toBe("second");
});

it("applies PAX sizes and uses the override to find the following entry", () => {
  const content = Buffer.alloc(513, "a");
  const data = Buffer.concat([
    tarEntry("pax", paxRecord("size", "513"), { type: "x" }),
    tarEntry("package/large.txt", content, { size: "00000000001\0" }),
    tarEntry("package/next.txt", "next"),
    Buffer.alloc(1024),
  ]);
  const entries = [...readTarEntries(data)];

  expect(entries.map((entry) => entry.path)).toEqual(["package/large.txt", "package/next.txt"]);
  expect(entries[0].content).toEqual(content);
  expect(Buffer.from(entries[1].content).toString()).toBe("next");
});

it("rejects unsafe paths supplied by PAX headers", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("pax", paxRecord("path", "package/../../evil.txt"), { type: "x" }),
      tarEntry("package/safe.txt", "evil"),
      Buffer.alloc(1024),
    ]),
  );

  await expect(extractTarball(tarball, join(root, "out"), { strip: 1 })).rejects.toThrow(
    'Tar entry "package/../../evil.txt" points outside the extraction directory.',
  );
  expect(await readdir(root)).toEqual(["out"]);
});

it.each([`${"0".repeat(16_384)}1 path=a\n`, "12 path=a", "999 path=a\n"])(
  "rejects malformed PAX record lengths",
  async (record) => {
    const tarball = gzipSync(
      Buffer.concat([
        tarEntry("pax", record, { type: "x" }),
        tarEntry("package/ok.txt", "ok"),
        Buffer.alloc(1024),
      ]),
    );

    await expect(extractTarball(tarball, join(root, "out"), { strip: 1 })).rejects.toThrow(
      "Invalid PAX record length.",
    );
    expect(await readdir(root)).toEqual(["out"]);
  },
);

it("extracts safe paths whose names start with two dots", async () => {
  const tarball = gzipSync(
    Buffer.concat([tarEntry("package/..data/index.js", "safe"), Buffer.alloc(1024)]),
  );
  const dest = join(root, "out");

  await extractTarball(tarball, dest, { strip: 1 });

  expect(await readFile(join(dest, "..data", "index.js"), "utf8")).toBe("safe");
});

it("rejects gzip payloads too short to contain a tar header", async () => {
  const tarball = gzipSync(Buffer.from("short"));
  const dest = join(root, "out");

  await expect(extractTarball(tarball, dest)).rejects.toThrow(
    "Tar archive is too short to contain a header.",
  );
  expect(await readdir(root)).toEqual([]);
});

it("rejects corrupted headers", async () => {
  const entry = tarEntry("package/ok.txt", "ok");
  entry[0] = "x".charCodeAt(0);
  await expect(extractTarball(gzipSync(entry), join(root, "out"))).rejects.toThrow(
    "Invalid tar header checksum.",
  );
});

it("rejects archives that expand beyond the decompression limit", async () => {
  const tarball = gzipSync(Buffer.alloc(8 * 1024 * 1024));

  await expect(extractTarball(tarball, join(root, "out"))).rejects.toThrow(
    "Tar archive exceeds the maximum decompressed size",
  );
  expect(await readdir(root)).toEqual([]);
});

it("rejects negative entry sizes before attempting to process them", () => {
  const entry = tarEntry("package/invalid", "", { size: "-0000001000\0" });

  expect(() => readTarEntries(entry).next()).toThrow("Invalid tar entry size.");
});

it("rejects negative metadata sizes without processing subsequent entries", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("pax", "", { type: "x", size: "-0000000001\0" }),
      tarEntry("package/ok.txt", "ok"),
      Buffer.alloc(1024),
    ]),
  );

  await expect(extractTarball(tarball, join(root, "out"), { strip: 1 })).rejects.toThrow(
    "Invalid tar entry size.",
  );
});

it.each(["11 size=-1\n", "17 size=Infinity\n"])("rejects invalid PAX size %s", async (record) => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("pax", record, { type: "x" }),
      tarEntry("package/ok.txt", ""),
      Buffer.alloc(1024),
    ]),
  );

  await expect(extractTarball(tarball, join(root, "out"), { strip: 1 })).rejects.toThrow(
    "Invalid tar entry size.",
  );
});

it("does not apply PAX file sizes to intervening GNU long-name headers", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("pax", "9 size=4\n", { type: "x" }),
      tarEntry("longname", "package/renamed.txt\0", { type: "L" }),
      tarEntry("package/ignored.txt", "data"),
      Buffer.alloc(1024),
    ]),
  );
  const dest = join(root, "out");

  await extractTarball(tarball, dest, { strip: 1 });

  expect(await readFile(join(dest, "renamed.txt"), "utf8")).toBe("data");
});

it("rejects multiple PAX headers for the same entry", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("pax1", "29 path=package/from-pax.txt\n", { type: "x" }),
      tarEntry("pax2", "9 size=4\n", { type: "x" }),
      tarEntry("package/header.txt", "data"),
      Buffer.alloc(1024),
    ]),
  );

  await expect(extractTarball(tarball, join(root, "out"), { strip: 1 })).rejects.toThrow(
    "Multiple PAX headers for the same tar entry.",
  );
});

function tarEntry(
  name: string,
  content: string | Buffer,
  options: { type?: string; size?: string; linkname?: string } = {},
): Buffer {
  const contentBytes = Buffer.isBuffer(content) ? content : Buffer.from(content);
  const header = Buffer.alloc(512);
  header.write(name, 0);
  header.write(options.linkname ?? "", 157);
  header.write("0000644\0", 100);
  header.write(options.size ?? contentBytes.length.toString(8).padStart(11, "0") + "\0", 124);
  header.write(options.type ?? "0", 156);
  header.write("ustar\x0000", 257);
  header.fill(0x20, 148, 156);
  const checksum = header.reduce((sum, byte) => sum + byte, 0);
  header.write(checksum.toString(8).padStart(6, "0") + "\0 ", 148);
  const body = Buffer.alloc(Math.ceil(contentBytes.length / 512) * 512);
  contentBytes.copy(body);
  return Buffer.concat([header, body]);
}

function paxRecord(key: string, value: string): Buffer {
  const record = Buffer.from(`${key}=${value}\n`);
  let length = record.length + 2;
  while (String(length).length + 1 + record.length !== length) {
    length = String(length).length + 1 + record.length;
  }
  return Buffer.concat([Buffer.from(`${length} `), record]);
}
