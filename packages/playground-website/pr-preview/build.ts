// Builds the self-contained "Playground preview" PR artifact: an explorer of the playground samples
// affected by the PR, with their source, emitter output and diagnostics compiled with the PR build,
// diffed against the base branch's committed sample snapshots.
//
// Usage: node pr-preview/build.ts <output.html> --playground-url <url> [--base <git-ref>] [--commit <sha>]
// The PR side is the current working tree, so the packages must be built first.
import {
  compile,
  getSourceLocation,
  NodeHost,
  NoTarget,
  resolveCompilerOptions,
  type CompilerHost,
  type Diagnostic,
} from "@typespec/compiler";
import { createUrlStateStorage } from "@typespec/playground/state-storage";
import { loadSampleCatalog, type SampleEntry } from "@typespec/samples";
import { execFileSync } from "node:child_process";
import { mkdir, readFile, writeFile } from "node:fs/promises";
import { dirname, relative, resolve, sep } from "node:path";
import { parseArgs } from "node:util";

const repoRoot = resolve(import.meta.dirname, "../../..");
const samplesRoot = resolve(repoRoot, "packages/samples");
const specsDir = resolve(samplesRoot, "specs");
const snapshotsDir = resolve(samplesRoot, "test/output");
// Keeps the artifact a reasonable size when a PR regenerates every sample.
const MAX_SAMPLES = 20;

interface PreviewFile {
  path: string;
  /** Content on the base branch, undefined when the file is new. */
  base?: string;
  /** Content in the PR, undefined when the file was removed. */
  head?: string;
}

interface PreviewDiagnostic {
  severity: string;
  code: string;
  message: string;
  location?: string;
}

interface PreviewSample {
  id: string;
  title: string;
  description: string;
  isNew: boolean;
  playgroundUrl: string;
  source: PreviewFile;
  outputs: PreviewFile[];
  diagnostics: PreviewDiagnostic[];
}

const { values, positionals } = parseArgs({
  allowPositionals: true,
  options: {
    "playground-url": { type: "string" },
    base: { type: "string", default: "HEAD^1" },
    commit: { type: "string" },
  },
});
const outputFile = positionals[0];
const playgroundUrl = values["playground-url"];
if (outputFile === undefined || playgroundUrl === undefined) {
  throw new Error(
    "Usage: node pr-preview/build.ts <output.html> --playground-url <url> [--base <git-ref>]",
  );
}
const baseRef = git("rev-parse", values.base);

const changedFiles = git("diff", "--name-only", baseRef)
  .split("\n")
  .filter((x) => x !== "");
const catalog = await loadSampleCatalog(specsDir);
const affected = catalog.samples.filter((sample) => sample.playground && isAffected(sample));
const samples: PreviewSample[] = [];
for (const sample of affected.slice(0, MAX_SAMPLES)) {
  samples.push(await buildSample(sample));
}

const data = {
  commit: values.commit ?? git("rev-parse", "HEAD"),
  baseCommit: baseRef,
  playgroundUrl,
  omittedSamples: affected.length - samples.length,
  samples,
};
const template = await readFile(resolve(import.meta.dirname, "template.html"), "utf-8");
// Escape "<" so sample content can't close the inline script element.
const html = template.replace("/*__PREVIEW_DATA__*/ null", () =>
  JSON.stringify(data).replace(/</g, "\\u003c"),
);
await mkdir(dirname(resolve(outputFile)), { recursive: true });
await writeFile(outputFile, html);
// eslint-disable-next-line no-console
console.log(
  `Wrote playground preview for ${samples.length} sample(s) (${Math.round(html.length / 1024)} KB) to ${outputFile}`,
);

function isAffected(sample: SampleEntry): boolean {
  const dirs = [sample.directory, resolve(snapshotsDir, sample.id)].map(
    (x) => repoRelative(x) + "/",
  );
  return changedFiles.some((file) => dirs.some((dir) => file.startsWith(dir)));
}

async function buildSample(sample: SampleEntry): Promise<PreviewSample> {
  const mainFile = resolve(sample.directory, "main.tsp");
  const source = await readFile(mainFile, "utf-8");
  const outputDir = resolve(snapshotsDir, sample.id);
  const outputs = new Map<string, string>();
  // Same capture as the sample snapshot tests, so paths line up with the committed snapshots.
  const host: CompilerHost = {
    ...NodeHost,
    mkdirp: (path: string) => Promise.resolve(path),
    rm: () => Promise.resolve(),
    writeFile: async (path: string, content: string) => {
      outputs.set(toPosix(relative(outputDir, path)), content);
    },
  };

  const [options, optionDiagnostics] = await resolveCompilerOptions(host, {
    cwd: samplesRoot,
    entrypoint: sample.directory,
    overrides: { outputDir },
  });
  const diagnostics: readonly Diagnostic[] =
    optionDiagnostics.length > 0
      ? optionDiagnostics
      : (await compile(host, mainFile, options)).diagnostics;

  const snapshotPrefix = repoRelative(outputDir) + "/";
  const baseOutputs = new Map(
    git("ls-tree", "-r", "--name-only", baseRef, "--", snapshotPrefix)
      .split("\n")
      .filter((x) => x !== "")
      .map((file) => [file.slice(snapshotPrefix.length), gitShow(file)]),
  );
  const outputPaths = [...new Set([...outputs.keys(), ...baseOutputs.keys()])].sort();
  const baseSource = gitShow(repoRelative(mainFile));

  // Same settings the playground uses when loading the sample from its gallery.
  // JSON values are valid YAML.
  const tspconfig = [
    `emit:`,
    `  - ${JSON.stringify(options.emit?.[0])}`,
    ...(options.linterRuleSet ? [`linter: ${JSON.stringify(options.linterRuleSet)}`] : []),
  ].join("\n");
  const params = createUrlStateStorage({
    content: { queryParam: "c", compress: "lz-base64" },
    tspconfig: { queryParam: "tspconfig", compress: "lz-base64" },
  }).resolveSearchParams({ content: source, tspconfig });

  return {
    id: sample.id,
    title: sample.config.title,
    description: sample.config.description,
    isNew: baseSource === undefined,
    playgroundUrl: `${playgroundUrl}?${params}`,
    source: { path: "main.tsp", base: baseSource, head: source },
    outputs: outputPaths.map((path) => ({
      path,
      base: baseOutputs.get(path),
      head: outputs.get(path),
    })),
    diagnostics: diagnostics.map((x) => formatDiagnostic(x, sample.directory)),
  };
}

function formatDiagnostic(diagnostic: Diagnostic, sampleDir: string): PreviewDiagnostic {
  let location: string | undefined;
  if (diagnostic.target !== NoTarget) {
    const source = getSourceLocation(diagnostic.target, { locateId: true });
    if (source && !source.isSynthetic) {
      const { line, character } = source.file.getLineAndCharacterOfPosition(source.pos);
      location = `${toPosix(relative(sampleDir, source.file.path))}:${line + 1}:${character + 1}`;
    }
  }
  return {
    severity: diagnostic.severity,
    code: String(diagnostic.code),
    message: diagnostic.message,
    location,
  };
}

/** Read a file at the base commit, or undefined when it doesn't exist there. */
function gitShow(path: string): string | undefined {
  try {
    return execFileSync("git", ["show", `${baseRef}:${path}`], {
      cwd: repoRoot,
      encoding: "utf-8",
      stdio: ["ignore", "pipe", "ignore"],
      maxBuffer: 64 * 1024 * 1024,
    });
  } catch {
    return undefined;
  }
}

function git(...args: string[]): string {
  return execFileSync("git", args, { cwd: repoRoot, encoding: "utf-8" }).trim();
}

function repoRelative(path: string): string {
  return toPosix(relative(repoRoot, path));
}

function toPosix(path: string): string {
  return path.split(sep).join("/");
}
