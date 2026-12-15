/**
 * Builds a "Breaking change report" for the current branch.
 *
 * For every package that has an `api-extractor` script and whose `src/` changed since the merge-base
 * with `--base`, extracts the public API (api-extractor doc model) at the merge-base and at HEAD,
 * diffs them and cross-checks the result against the chronus changesets added in the branch.
 *
 * Usage: node eng/common/scripts/breaking-change-report.ts --base main --out report.md
 */
import { spawnSync } from "child_process";
import {
  existsSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  writeFileSync,
} from "fs";
import { tmpdir } from "os";
import { dirname, join } from "path";
import { parseArgs } from "util";
import { repoRoot } from "./helpers.ts";

interface ApiPackage {
  name: string;
  dir: string;
}

interface ApiItem {
  kind: string;
  name: string;
  parent?: string;
  signature: string;
  deprecated: boolean;
}

interface PackageDiff {
  pkg: string;
  removed: ApiItem[];
  added: ApiItem[];
  changed: { before: ApiItem; after: ApiItem }[];
  deprecated: ApiItem[];
}

interface Changeset {
  file: string;
  changeKind: string;
  packages: string[];
}

const MAX_ITEMS_PER_SECTION = 50;
const policyUrl = "https://typespec.io/docs/handbook/breaking-change-policy/";

const { values: args } = parseArgs({
  options: {
    base: { type: "string", default: "main" },
    out: { type: "string", default: "breaking-change-report.md" },
  },
});

function run(command: string, cmdArgs: string[], cwd: string = repoRoot): string {
  const result = spawnSync(command, cmdArgs, { cwd, encoding: "utf-8", shell: false });
  if (result.status !== 0) {
    throw new Error(`${command} ${cmdArgs.join(" ")} failed:\n${result.stderr}`);
  }
  return result.stdout.trim();
}

function runInherit(command: string, cmdArgs: string[], cwd: string): number {
  return spawnSync(command, cmdArgs, { cwd, stdio: "inherit", shell: false }).status ?? 1;
}

function findApiPackages(root: string): ApiPackage[] {
  const packagesDir = join(root, "packages");
  return readdirSync(packagesDir)
    .map((dir) => join(packagesDir, dir, "package.json"))
    .filter((file) => existsSync(file))
    .map((file) => ({ file, pkg: JSON.parse(readFileSync(file, "utf-8")) }))
    .filter(({ pkg }) => pkg.scripts?.["api-extractor"])
    .map(({ file, pkg }) => ({ name: pkg.name, dir: join(file, "..").slice(root.length + 1) }));
}

/** Build the given packages in `root` and return their api-extractor doc models by package name. */
function extractApi(root: string, packages: ApiPackage[]): Map<string, any> {
  const filters = packages.flatMap((p) => ["--filter", `${p.name}...`]);
  if (runInherit("pnpm", ["-r", ...filters, "build"], root) !== 0) {
    throw new Error(`Build failed in ${root}`);
  }
  const models = new Map<string, any>();
  for (const pkg of packages) {
    const pkgDir = join(root, pkg.dir);
    // api-extractor exits non-zero for doc lint errors but still writes the doc model.
    runInherit("pnpm", ["run", "api-extractor"], pkgDir);
    const modelPath = join(pkgDir, "temp", `${pkg.name.split("/").pop()}.api.json`);
    if (!existsSync(modelPath)) {
      throw new Error(`api-extractor did not produce ${modelPath}`);
    }
    models.set(pkg.name, JSON.parse(readFileSync(modelPath, "utf-8")));
  }
  return models;
}

function flattenApi(model: any): Map<string, ApiItem> {
  const items = new Map<string, ApiItem>();
  const visit = (node: any, parent: string | undefined) => {
    for (const member of node.members ?? []) {
      const name = displayName(member.canonicalReference);
      items.set(member.canonicalReference, {
        kind: member.kind,
        name,
        parent,
        signature: (member.excerptTokens ?? [])
          .map((t: any) => t.text)
          .join("")
          .replace(/\s+/g, " ")
          .trim(),
        deprecated: /@deprecated\b/.test(member.docComment ?? ""),
      });
      visit(member, member.canonicalReference);
    }
  };
  for (const entryPoint of model?.members ?? []) {
    visit(entryPoint, undefined);
  }
  return items;
}

/** `@typespec/compiler!Program#getOption:member(1)` -> `Program.getOption` */
function displayName(canonicalReference: string): string {
  return canonicalReference
    .slice(canonicalReference.indexOf("!") + 1)
    .replace(/:[a-z]+(\(\d+\))?/g, "")
    .replace(/[#~]/g, ".");
}

function diffApi(pkg: string, base: Map<string, ApiItem>, head: Map<string, ApiItem>): PackageDiff {
  const diff: PackageDiff = { pkg, removed: [], added: [], changed: [], deprecated: [] };
  for (const [ref, before] of base) {
    const after = head.get(ref);
    if (!after) {
      // Only report the top-most removed item.
      if (!before.parent || head.has(before.parent)) diff.removed.push(before);
    } else {
      if (after.signature !== before.signature) diff.changed.push({ before, after });
      if (after.deprecated && !before.deprecated) diff.deprecated.push(after);
    }
  }
  for (const [ref, after] of head) {
    if (!base.has(ref) && (!after.parent || base.has(after.parent))) diff.added.push(after);
  }
  return diff;
}

function readAddedChangesets(mergeBase: string): Changeset[] {
  const files = run("git", [
    "diff",
    "--name-only",
    "--diff-filter=A",
    mergeBase,
    "HEAD",
    "--",
    ".chronus/changes",
  ])
    .split("\n")
    .filter((f) => f.endsWith(".md"));
  return files.map((file) => {
    const frontMatter = readFileSync(join(repoRoot, file), "utf-8").split("---")[1] ?? "";
    return {
      file,
      changeKind: /changeKind:\s*(\S+)/.exec(frontMatter)?.[1] ?? "",
      packages: [...frontMatter.matchAll(/^\s*-\s*"?([^"\n]+)"?\s*$/gm)].map((m) => m[1].trim()),
    };
  });
}

function checkChangesets(diff: PackageDiff, changesets: Changeset[]): string[] {
  const kinds = new Set(
    changesets.filter((c) => c.packages.includes(diff.pkg)).map((c) => c.changeKind),
  );
  const kindList = kinds.size ? [...kinds].map((k) => `\`${k}\``).join(", ") : "none";
  const findings: string[] = [];
  const breakingCount = diff.removed.length + diff.changed.length;
  if (breakingCount > 0 && !kinds.has("breaking")) {
    findings.push(
      `🔴 **${diff.pkg}**: ${breakingCount} removed or changed export(s) but the changesets are ${kindList}. ` +
        `Use a \`breaking\` changeset, or confirm the change is non-breaking (e.g. a widened type) or a clear bug fix.`,
    );
  }
  if (diff.added.length > 0 && !kinds.has("feature") && !kinds.has("breaking")) {
    findings.push(
      `🟡 **${diff.pkg}**: ${diff.added.length} new export(s) but the changesets are ${kindList}. New public API is usually a \`feature\`.`,
    );
  }
  if (diff.deprecated.length > 0 && !kinds.has("deprecation") && !kinds.has("breaking")) {
    findings.push(
      `🟡 **${diff.pkg}**: ${diff.deprecated.length} newly deprecated export(s) but the changesets are ${kindList}. Consider a \`deprecation\` changeset.`,
    );
  }
  return findings;
}

function renderSection(title: string, lines: string[][]): string {
  if (lines.length === 0) return "";
  const shown = lines.slice(0, MAX_ITEMS_PER_SECTION).flat();
  const more =
    lines.length > MAX_ITEMS_PER_SECTION
      ? `\n_…and ${lines.length - MAX_ITEMS_PER_SECTION} more._\n`
      : "";
  return `\n**${title}**\n\n\`\`\`diff\n${shown.join("\n")}\n\`\`\`\n${more}`;
}

function renderReport(diffs: PackageDiff[], changesets: Changeset[], baseSha: string): string {
  const findings = diffs.flatMap((d) => checkChangesets(d, changesets));
  const rows = diffs.map((d) => {
    const kinds = [
      ...new Set(
        changesets.filter((c) => c.packages.includes(d.pkg)).map((c) => `\`${c.changeKind}\``),
      ),
    ];
    const status =
      d.removed.length + d.changed.length > 0
        ? "🔴 Review"
        : d.added.length + d.deprecated.length > 0
          ? "🟢 Additive"
          : "⚪ No change";
    return `| \`${d.pkg}\` | ${d.removed.length} | ${d.changed.length} | ${d.added.length} | ${d.deprecated.length} | ${kinds.join(", ") || "none"} | ${status} |`;
  });

  const details = diffs
    .filter((d) => d.removed.length + d.changed.length + d.added.length + d.deprecated.length > 0)
    .map((d) => {
      const body = [
        renderSection(
          "Removed",
          d.removed.map((i) => [`- ${i.signature || i.name}`]),
        ),
        renderSection(
          "Changed",
          d.changed.map(({ before, after }) => [
            `  // ${after.name}`,
            `- ${before.signature}`,
            `+ ${after.signature}`,
          ]),
        ),
        renderSection(
          "Added",
          d.added.map((i) => [`+ ${i.signature || i.name}`]),
        ),
        renderSection(
          "Deprecated",
          d.deprecated.map((i) => [`! ${i.name}`]),
        ),
      ].join("");
      return `<details><summary><code>${d.pkg}</code></summary>\n${body}\n</details>`;
    });

  return [
    "## Breaking change report",
    "",
    `Public API (api-extractor, main entrypoint) of the changed packages compared with the merge-base \`${baseSha.slice(0, 10)}\`. ` +
      `See the [breaking change policy](${policyUrl}) for what counts as breaking.`,
    "",
    "| Package | Removed | Changed | Added | Deprecated | Changesets | Status |",
    "| --- | ---: | ---: | ---: | ---: | --- | --- |",
    ...rows,
    "",
    "### Changeset check",
    "",
    findings.length
      ? findings.map((f) => `- ${f}`).join("\n")
      : "✅ Changesets are consistent with the API changes.",
    "",
    ...(details.length ? ["### Details", "", ...details, ""] : []),
    "_Removed or changed signatures are flagged for review: a widened parameter or an added optional parameter is not breaking. " +
      "Subpath exports (e.g. `/testing`, `/experimental`) are not covered._",
    "",
  ].join("\n");
}

function main() {
  const mergeBase = run("git", ["merge-base", args.base!, "HEAD"]);
  const changedFiles = run("git", ["diff", "--name-only", mergeBase, "HEAD"]).split("\n");
  const packages = findApiPackages(repoRoot).filter((p) =>
    changedFiles.some((f) => f.startsWith(`${p.dir}/src/`)),
  );
  if (packages.length === 0) {
    console.log("No package with a public API report changed. Skipping report.");
    return;
  }
  console.log(`Packages to compare: ${packages.map((p) => p.name).join(", ")}`);

  const headModels = extractApi(repoRoot, packages);

  const baseDir = mkdtempSync(join(tmpdir(), "typespec-api-base-"));
  let baseModels: Map<string, any>;
  try {
    run("git", ["worktree", "add", "--detach", baseDir, mergeBase]);
    if (runInherit("pnpm", ["install", "--frozen-lockfile"], baseDir) !== 0) {
      throw new Error("pnpm install failed for the merge-base");
    }
    const basePackages = findApiPackages(baseDir);
    baseModels = extractApi(
      baseDir,
      packages.filter((p) => basePackages.some((b) => b.name === p.name)),
    );
  } finally {
    spawnSync("git", ["worktree", "remove", "--force", baseDir], { cwd: repoRoot });
    rmSync(baseDir, { recursive: true, force: true });
  }

  const diffs = packages.map((p) =>
    diffApi(p.name, flattenApi(baseModels.get(p.name)), flattenApi(headModels.get(p.name))),
  );
  const report = renderReport(diffs, readAddedChangesets(mergeBase), mergeBase);
  mkdirSync(dirname(args.out!), { recursive: true });
  writeFileSync(args.out!, report);
  console.log(report);
}

main();
