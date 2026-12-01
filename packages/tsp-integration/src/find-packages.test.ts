import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import * as tar from "tar";
import { expect, it } from "vitest";
import { findPackagesFromTgzArtifactDir } from "./find-packages.js";

it("discovers package names from tarball manifests", async () => {
  const root = await mkdtemp(join(tmpdir(), "tsp-integration-packages-"));
  try {
    const source = join(root, "source");
    const artifacts = join(root, "artifacts");
    const archive = join(artifacts, "renamed.tgz");
    await mkdir(source);
    await mkdir(artifacts);
    await writeFile(join(source, "package.json"), JSON.stringify({ name: "@scope/example" }));
    await writeFile(join(source, "README.md"), "example");
    await tar.c({ cwd: source, file: archive, gzip: true, prefix: "package/" }, ["package.json"]);
    await tar.c(
      { cwd: source, file: join(artifacts, "no-manifest.tgz"), gzip: true, prefix: "package/" },
      ["README.md"],
    );

    expect(await findPackagesFromTgzArtifactDir(artifacts)).toEqual({
      "@scope/example": { name: "@scope/example", path: archive },
    });
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
