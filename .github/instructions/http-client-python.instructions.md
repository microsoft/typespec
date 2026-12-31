---
applyTo: "packages/http-client-python/**/*"
---

# @typespec/http-client-python Development

Use the package-specific workflow below instead of the repository-level pnpm build and test commands. Paths below are relative to `packages/http-client-python` unless noted otherwise.

## Read the Relevant Package Documentation

Before making non-trivial changes, read the relevant sections rather than duplicating their instructions:

- [`CONTRIBUTING.md`](../../packages/http-client-python/CONTRIBUTING.md): setup, regeneration and test commands, debugging, PR checklist, downstream CI, and releases.
- [`ARCHITECTURE.md`](../../packages/http-client-python/ARCHITECTURE.md): the TypeScript-to-YAML-to-Python pipeline, directory layout, and browser runtime.
- [`README.md`](../../packages/http-client-python/README.md): user-facing emitter options.

## Critical Guardrails

- Run `npm` commands from this package, which is excluded from the root pnpm workspace. Run changelog commands from the repository root.
- Build after TypeScript changes before regeneration, documentation generation, or external compilation. Emitter unit tests run directly on TypeScript sources and do not require a build. For Python changes, follow the [generator workflow](../../packages/http-client-python/CONTRIBUTING.md#generator-changes-python); do not assume an editable install or test stale generated packages.
- Preserve tracked hand-authored fixtures under `tests/generated/`. Only ignored generated output is disposable; see [generated output and fixtures](../../packages/http-client-python/CONTRIBUTING.md#generated-output-and-fixtures).
- Do not edit README emitter options or website reference docs by hand. Update `emitter/src/lib.ts` and follow [Updating Emitter Option Documentation](../../packages/http-client-python/CONTRIBUTING.md#updating-emitter-option-documentation).
- When reproducing an external spec, preserve its namespace configuration and check flavor inference; see [Debugging](../../packages/http-client-python/CONTRIBUTING.md#debugging).
- Keep shared regeneration helpers compatible with the downstream branded emitter; see [Downstream Testing](../../packages/http-client-python/CONTRIBUTING.md#downstream-testing).
- If Python dependencies change, follow the [browser runtime requirements](../../packages/http-client-python/ARCHITECTURE.md#browser-runtime). A normal build does not validate browser wheel bundling.
