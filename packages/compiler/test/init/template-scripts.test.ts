import { readFileSync, readdirSync } from "fs";
import { dirname, join, resolve } from "path";
import { fileURLToPath } from "url";
import { describe, expect, it } from "vitest";

const __dirname = dirname(fileURLToPath(import.meta.url));
const templatesRoot = resolve(__dirname, "../../templates");

/** Every template package.json, including the ones generated into `__snapshots__`. */
function templatePackageJsonPaths(): string[] {
  const paths: string[] = [];
  for (const entry of readdirSync(templatesRoot, { withFileTypes: true })) {
    if (!entry.isDirectory()) continue;
    const dir = join(templatesRoot, entry.name);
    if (entry.name === "__snapshots__") {
      for (const template of readdirSync(dir, { withFileTypes: true })) {
        if (template.isDirectory()) {
          paths.push(join(dir, template.name, "package.json"));
        }
      }
    } else {
      paths.push(join(dir, "package.json"));
    }
  }
  return paths;
}

describe("init templates", () => {
  // npm runs scripts through cmd.exe on Windows, which does not treat `'` as a
  // quote. A single-quoted argument therefore reaches the program with the
  // quotes still in it, and a glob pattern that matches nothing is silently
  // accepted by tools such as `node --test`.
  it("quotes no script argument with single quotes", () => {
    const offenders: string[] = [];
    for (const path of templatePackageJsonPaths()) {
      let pkg: { scripts?: Record<string, string> };
      try {
        pkg = JSON.parse(readFileSync(path, "utf-8"));
      } catch {
        continue; // template without a package.json
      }
      for (const [name, script] of Object.entries(pkg.scripts ?? {})) {
        if (/'[^']*'/.test(script)) {
          offenders.push(`${path}: scripts.${name} = ${script}`);
        }
      }
    }
    expect(offenders).toEqual([]);
  });
});
