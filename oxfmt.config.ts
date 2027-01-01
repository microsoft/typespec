import { defineConfig } from "oxfmt";

// TypeSpec (.tsp) files are not supported by oxfmt; they are formatted by `tsp format` (see `format:tsp` script).
export default defineConfig({
  printWidth: 100,
  endOfLine: "lf",
  sortPackageJson: false,
  // Mirrors the ordering of TypeScript's "organize imports": non-relative then relative
  // specifiers, with blocks separated by blank lines or comments sorted independently.
  sortImports: {
    groups: [
      ["builtin", "external", "internal", "subpath", "unknown"],
      ["parent", "sibling", "index"],
    ],
    newlinesBetween: false,
    partitionByNewline: true,
    partitionByComment: true,
  },
  ignorePatterns: [
    "**/dist/",
    "**/dist-dev/",
    "**/test/output/",
    "**/bin/",
    "**/out/",
    "**/obj/",
    "**/.vs/",
    "**/.docusaurus/",
    "**/coverage/",
    ".chronus/changes/",

    // Agentic workflow lock files
    "**/*.lock.yml",
    ".github/workflows/agentics-maintenance.yml",

    // Emu spec file, formatting is wrong
    "spec.emu.html",

    // Standard files that should not be edited
    "SECURITY.md",
    "CODE_OF_CONDUCT.md",

    // Auto-generated files
    "**/CHANGELOG.md",
    "website/src/content/docs/docs/**/reference/",
    "website/src/content/docs/docs/standard-library/built-in-decorators.md",
    "website/src/content/docs/docs/standard-library/built-in-data-types.md",
    "website/playground-versions.json",
    "packages/compiler/templates/scaffolding.json",
    "packages/compiler/templates/__snapshots__/",
    "eng/feeds/",
    "grammars/",
    "**/tspCodeModel.json",
    "packages/http-client-csharp/generator/**/TestProjects/**/*.json",
    "packages/http-client-java/generator/http-client-generator-test/**/*.json",
    "packages/http-client-java/generator/http-client-generator-clientcore-test/**/*.json",
    "packages/http-client-js/test/e2e/generated/",
    "packages/http-client-js/dist-test",
    "packages/http-server-csharp/test/snapshots/sample-service/",
    "packages/typespec-vscode/swagger-ui/swagger-ui*",

    // Docs with code
    "docs/samples/client/csharp/oauth/readme.md",
    "packages/http-client-csharp/generator/docs/architecture.md",
  ],
});
