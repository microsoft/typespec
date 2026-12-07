import { execFileSync } from "child_process";
import { mkdir, mkdtemp, readdir, readFile, rm, stat, writeFile } from "fs/promises";
import { tmpdir } from "os";
import { join } from "path";
import { afterEach, beforeEach, expect, it } from "vitest";
import { gzipSync } from "zlib";
import { extractTarball } from "../../src/package-manger/tar.js";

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

it("skips entries that would escape the destination", async () => {
  const tarball = gzipSync(
    Buffer.concat([
      tarEntry("package/../../evil.txt", "evil"),
      tarEntry("package/ok.txt", "ok"),
      Buffer.alloc(1024),
    ]),
  );
  const dest = join(root, "out");
  await extractTarball(tarball, dest, { strip: 1 });

  expect(await readdir(dest)).toEqual(["ok.txt"]);
  expect(await readdir(root)).toEqual(["out"]);
});

it("rejects corrupted headers", async () => {
  const entry = tarEntry("package/ok.txt", "ok");
  entry[0] = "x".charCodeAt(0);
  await expect(extractTarball(gzipSync(entry), join(root, "out"))).rejects.toThrow(
    "Invalid tar header checksum.",
  );
});

function tarEntry(name: string, content: string): Buffer {
  const header = Buffer.alloc(512);
  header.write(name, 0);
  header.write("0000644\0", 100);
  header.write(content.length.toString(8).padStart(11, "0") + "\0", 124);
  header.write("0", 156);
  header.write("ustar\x0000", 257);
  header.fill(0x20, 148, 156);
  const checksum = header.reduce((sum, byte) => sum + byte, 0);
  header.write(checksum.toString(8).padStart(6, "0") + "\0 ", 148);
  const body = Buffer.alloc(Math.ceil(content.length / 512) * 512);
  body.write(content);
  return Buffer.concat([header, body]);
}
