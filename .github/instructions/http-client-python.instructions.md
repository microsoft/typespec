---
applyTo: "packages/http-client-python/**/*"
---

# @typespec/http-client-python Development

These instructions supplement the repository-level `.github/copilot-instructions.md` for `packages/http-client-python`. All relative paths below are relative to `<repository-root>/packages/http-client-python` unless noted otherwise.

## Canonical Documentation (Read, Do Not Duplicate)

Before making non-trivial changes, read the relevant package doc rather than guessing:

- [`ARCHITECTURE.md`](../../packages/http-client-python/ARCHITECTURE.md) — Two-stage pipeline (`emitter/` TypeScript -> YAML -> `generator/pygen/` Python preprocess & Jinja2 codegen), directory layout, and browser/Pyodide wheel bundling.
- [`CONTRIBUTING.md`](../../packages/http-client-python/CONTRIBUTING.md) — Prerequisites, PR checklist, downstream `@azure-tools/typespec-python` CI, and the `publish/python-release-<MM-DD>` release flow.
- [`README.md`](../../packages/http-client-python/README.md) — User-facing emitter options. **Do not edit `README.md` emitter options or `website/src/content/docs/docs/emitters/clients/http-client-python/reference/` by hand.** Update `emitter/src/lib.ts`, then run `npm run build && npm run regen-docs`.

## Workspace & Environment Setup

- `packages/http-client-python` is excluded from the root `pnpm` workspace. Run all `npm` commands from `<repository-root>/packages/http-client-python`. Only `pnpm chronus add` (or `pnpm change add`) runs from the repository root.
- Full local setup (requires Node.js >= 22 and Python >= 3.10):
  1. `npm install` (or `npm install --ignore-scripts --package-lock=false` when refreshing `node_modules` without modifying `package-lock.json` or recreating the venv).
  2. `npm run setup` (compiles the TypeScript emitter and creates `venv/` with `pygen` installed in editable mode).
  3. Prepare tox and test tools:
     - Unix/macOS: `venv/bin/python eng/scripts/setup/prepare.py`
     - Windows: `.\venv\Scripts\python.exe eng\scripts\setup\prepare.py`

## Edit -> Build -> Regenerate -> Test Loop

- **TypeScript emitter (`emitter/src/`)**: Always run `npm run build` after changes. `npm run regenerate`, `npm run test:emitter`, and `npm run regen-docs` read the compiled `dist/` output.
- **Python generator (`generator/pygen/`)**: Installed editable in `venv/`. Changes take effect immediately on regeneration or unit test runs without rebuilding TypeScript.
- **Fast targeted regeneration**: While iterating, filter by flavor and spec pattern instead of regenerating everything:
  ```bash
  npm run regenerate -- --flavor unbranded --name type/array
  npm run regenerate -- --flavor azure --name authentication-api-key
  ```
  Run full `npm run regenerate` (both flavors) before finalizing.
- **Generated output is gitignored**: `tests/generated/<azure|unbranded>/` is recreated by `npm run regenerate` and is not tracked in git. Never commit generated SDK files. Run `npm run check-unstaged` to verify regeneration leaves no tracked diffs.

## Testing & Validation

### Where to add tests

- **Emitter unit tests (TypeScript)**: `emitter/test/*.test.ts` (Vitest).
- **Generator unit tests (Python)**: `tests/unit/test_*.py` (pytest, no Spector server required). Prefer these for `pygen` preprocessing, model/serialization logic, and option handling.
- **Spector mock-API e2e tests (Python)**: `tests/mock_api/shared/` (both flavors), `tests/mock_api/azure/` (Azure-only), `tests/mock_api/unbranded/` (unbranded-only).

### Test commands

```bash
# TypeScript emitter unit tests (fast)
npm run test:emitter

# Python generator unit tests (fast, no Spector server)
npm run test:generator -- --env=unittest

# Targeted Spector mock-API tests (supports --flavor=azure|unbranded and --name=<pytest -k pattern>)
npm run test:generator -- --flavor=azure --env=test --name=array

# Specific tox validation envs on generated packages: test, lint, mypy, pyright, apiview, sphinx, docs, ci, unittest
npm run test:generator -- --env=mypy,pyright
npm run test:generator -- --env=lint
npm run test:generator -- --env=apiview,sphinx

# Full local CI (check-unstaged + test:emitter + all generated tox envs)
npm run ci
```

### Source lint, typecheck, and format

Run before committing:

```bash
npm run lint         # Oxlint (emitter/, eng/scripts/) + pylint (generator/pygen)
npm run typecheck    # mypy + pyright on generator/pygen
npm run format       # Prettier (TS/JSON/docs) + Black (Python)
npm run format:check # Verify formatting without modifying files
```

## Debugging Emitter vs. Generator

- **Inspect the YAML code model** (emitter output before Python runs): compile with `--option "@typespec/http-client-python.emit-yaml-only=true"`.
- **Inspect upstream TCGC output (`SdkPackage`)**: compile the spec with `--emit @azure-tools/typespec-client-generator-core` before adding emitter debug logging.
- **Compiling an external spec with the local emitter**:
  - Pass `--emit <path-to-packages/http-client-python>` and prefix `--option` keys with `@typespec/http-client-python.`.
  - Pass `--option "@typespec/http-client-python.flavor=azure"` for branded output; omit `flavor` for unbranded output.
  - **Do not pass `namespace`** unless it is explicitly set in the spec's `tspconfig.yaml` — omitting it lets TCGC resolve `@clientNamespace` decorators without doubling namespace prefixes.

## Changelogs, Browser Runtime & Downstream Compatibility

- **Changelogs**: Add a change file from the repository root via `pnpm chronus add` (valid kinds in `.chronus/config.yaml`, e.g. `feature`, `fix`, `internal`, `dependencies`). Do not edit `CHANGELOG.md` manually.
- **Downstream branded emitter**: PRs automatically run CI for `@azure-tools/typespec-python` in `Azure/typespec-azure`. Keep changes (especially `eng/scripts/ci/regenerate-common.ts`) compatible with the branded wrapper.
- **Browser / Playground runtime**: Ordinary `npm run build` skips browser wheel bundling. If Python generator dependencies change, update `eng/playground-requirements.txt` with pinned SHA-256 hashes and validate with `npm run build:playground` (see `ARCHITECTURE.md`).
