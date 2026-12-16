#!/usr/bin/env node
import { spawnSync, type SpawnSyncOptions } from "node:child_process";
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { parseArgs } from "node:util";

/**
 * Prepares a TypeSpec release in the current checkout: optionally generates the release notes with
 * Copilot, consumes the pending changesets, and updates the files derived from package versions.
 * Committing and pushing is left to the caller (see `.github/workflows/prepare-release.yml`).
 */

const args = parseArgs({
  options: {
    "ai-release-notes": { type: "boolean" },
  },
});

const repoRoot = resolve(import.meta.dirname, "../../..");

if (args.values["ai-release-notes"]) {
  generateReleaseNotes();
}

step("Bumping versions");
run("pnpm", ["chronus", "version", "--exclude", "standalone"]);
run("pnpm", ["update-playground-versions"]);
run("pnpm", ["install", "--no-frozen-lockfile"]);

step("Rebuilding the compiler to update template versions");
run("pnpm", ["--filter", "@typespec/compiler...", "build"]);

console.log("\n✓ Release prepared");

function generateReleaseNotes() {
  step("Generating release notes with Copilot");
  const context = JSON.parse(
    run(
      "pnpm",
      [
        "--silent",
        "chronus",
        "ai-release-notes",
        "--context-only",
        "--format",
        "json",
        "--package",
        "@typespec/compiler",
      ],
      { stdio: ["ignore", "pipe", "inherit"] },
    ),
  );
  if (typeof context?.version !== "string" || typeof context?.releaseDate !== "string") {
    throw new Error("Chronus did not return a release version and date.");
  }

  const slug = `typespec-${context.version.replaceAll(".", "-")}`;
  const outputPath = resolve(repoRoot, `website/src/content/docs/release-notes/${slug}.mdx`);
  if (existsSync(outputPath)) {
    throw new Error(`Release notes already exist at ${outputPath}; refusing to overwrite them.`);
  }

  run("pnpm", [
    "chronus",
    "ai-release-notes",
    "--tool",
    "copilot",
    "--policy",
    "typespec-stable",
    "--policy",
    "typespec-preview",
    "--output",
    outputPath,
  ]);
  const notes = readFileSync(outputPath, "utf-8");
  if (!notes.trim()) {
    throw new Error("Chronus generated empty release notes.");
  }
  writeFileSync(
    outputPath,
    `---\nslug: release-notes/${slug}\ntitle: "${context.version}"\nreleaseDate: ${context.releaseDate}\nversion: "${context.version}"\n---\n\n${notes}`,
  );
  console.log(`Release notes written to ${outputPath}`);
}

function run(command: string, commandArgs: string[], options: SpawnSyncOptions = {}): string {
  console.log(`\n> ${command} ${commandArgs.join(" ")}`);
  const result = spawnSync(command, commandArgs, {
    cwd: repoRoot,
    stdio: "inherit",
    encoding: "utf-8",
    shell: process.platform === "win32",
    ...options,
  });
  if (result.error) {
    throw result.error;
  }
  if (result.status !== 0) {
    throw new Error(`${command} ${commandArgs.join(" ")} failed with exit code ${result.status}`);
  }
  return result.stdout?.toString() ?? "";
}

function step(message: string) {
  console.log(`\n==> ${message}`);
}
