import { execFileSync } from "node:child_process";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "pathe";
import { expect, it } from "vitest";
import { findPackagesFromTgzArtifactDir } from "./find-packages.js";

it("discovers package names from tarball manifests", async () => {
  const root = await mkdtemp(join(tmpdir(), "tsp-integration-packages-"));
  try {
    const source = join(root, "source");
    const packageDir = join(source, "package");
    const artifacts = join(root, "artifacts");
    const archive = join(artifacts, "renamed.tgz");
    await mkdir(packageDir, { recursive: true });
    await mkdir(artifacts);
    await writeFile(join(packageDir, "package.json"), JSON.stringify({ name: "@scope/example" }));
    await writeFile(join(packageDir, "README.md"), "example");
    execFileSync("tar", ["-czf", archive, "-C", source, "package"]);
    execFileSync("tar", [
      "-czf",
      join(artifacts, "no-manifest.tgz"),
      "-C",
      source,
      "package/README.md",
    ]);

    expect(await findPackagesFromTgzArtifactDir(artifacts)).toEqual({
      "@scope/example": { name: "@scope/example", path: archive },
    });
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
