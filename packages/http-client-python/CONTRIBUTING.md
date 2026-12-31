# Contributing to @typespec/http-client-python

Welcome! This guide will help you set up your development environment and contribute to the TypeSpec HTTP Client Python package.

## Table of Contents

- [Prerequisites](#prerequisites)
- [Getting Started](#getting-started)
- [Development Workflow](#development-workflow)
- [Creating Pull Requests](#creating-pull-requests)
- [Downstream Testing](#downstream-testing)
- [Release Process](#release-process)

## Prerequisites

Before you begin, ensure you have the following installed:

- [Node.js](https://nodejs.org/) (version 22 or higher)
- [npm](https://www.npmjs.com/) (comes with Node.js)
- [Python](https://www.python.org/) (version 3.10 or higher, for native generation and tests)
- [pnpm](https://pnpm.io/) (for repository-level changelog commands)
- [Git](https://git-scm.com/)

## Getting Started

### 1. Clone the Repository

```bash
git clone https://github.com/microsoft/typespec.git
cd typespec/packages/http-client-python
```

This package is excluded from the root pnpm workspace. Run the `npm` commands in this guide from `packages/http-client-python`, not the repository root. Run changelog commands from the repository root.

### 2. Install Dependencies

```bash
npm install
```

### 3. Set Up the Emitter and Generator

```bash
npm run setup
npm run prepare
```

`setup` builds the TypeScript emitter and installs a copy of the Python generator into `venv/`. It does not install the generator in editable mode. `prepare` installs Python development requirements, including tox. These scripts can be rerun after installation when refreshing the local environment.

### 4. Verify Installation

After building, you can verify everything is working correctly by running:

```bash
npm run regenerate
npm run ci
```

## Development Workflow

### Making Changes

1. **Create a feature branch** from the main branch:

   ```bash
   git checkout -b feature/your-feature-name
   ```

2. **Make your changes** to the codebase

3. **Build and test** your changes:

   ```bash
   npm run build
   npm run regenerate
   npm run test:generator -- --env=unittest
   npm run typecheck
   npm run ci
   ```

4. **Add a changeset** (required for all changes):

   ```bash
   # Navigate to the root of the TypeSpec repository
   cd ../../
   pnpm run change add
   ```

   Follow the prompts to describe your changes. This helps with automated changelog generation and versioning.

### Emitter Changes (TypeScript)

After editing `emitter/src/`, run `npm run build` before regeneration, documentation generation, or external compilation. These commands read the compiled `dist/` output.

Emitter unit tests (`npm run test:emitter`) run Vitest directly against TypeScript sources in `emitter/src/`. They do not require `npm run build` first.

Use `npm run watch` for continuous TypeScript compilation while editing.

### Generator Changes (Python)

Batch regeneration reads `generator/pygen/` from the checkout, so Python-only changes do not require a TypeScript rebuild. Native external-spec compilation uses the generator installed in `venv/`; run `npm run install` after Python changes to refresh that copy rather than assuming an editable install.

External-spec compilation with `use-pyodide=true` loads the generator wheel from `generator/dist/pygen-*.whl`. Run `npm run build` after Python changes to rebuild that wheel; `npm run install` only refreshes the native generator copy.

Template changes in `generator/pygen/codegen/templates/` (`.jinja2` files) follow the same workflow. Inspect the regenerated SDK files under `tests/generated/` to verify the emitted Python code.

Regenerate **before testing template or generated-runtime changes**. Some unit tests import generated packages, such as `specialwords._utils.model_base`, and the test runner installs existing generated output without regenerating it.

### Targeted Regeneration

Filter by flavor and relative spec path while iterating:

```bash
npm run regenerate -- --flavor unbranded --name type/array
npm run regenerate -- --flavor azure --name authentication/api-key
```

The `--name` filter matches slash-separated spec paths, not generated package names. For example, `authentication-api-key` does not match `authentication/api-key/main.tsp`.

**Every regeneration run first deletes ignored and untracked output for both flavors**, while preserving tracked hand-authored fixtures. Filtered runs replace generated output rather than accumulating packages; the examples above are independent.

Run full `npm run regenerate` for both flavors before the Python test and generated-package check commands below, including filtered tests. The test runner's `--name` option passes a pytest `-k` filter, but pytest still imports unrelated test modules during collection. Missing SDK packages can therefore cause collection failures even with `--name=array`.

### Generated Output and Fixtures

Most files under `tests/generated/<azure|unbranded>/` are ignored generated SDK output. Do not commit that output.

However, [`.gitignore`](./.gitignore) explicitly includes tracked hand-authored fixtures under the same directories. Preserve these files and any intentional changes to them. Examples include `_patch.py` files, the `authentication-union/pyproject.toml` fixture, and wrappers around `_generated/` packages. Regeneration cannot recreate these customizations.

Run `npm run check-unstaged` to detect unexpected tracked changes after regeneration. Review any differences rather than discarding tracked fixtures.

### Testing and Validation

Choose tests for the changed layer:

- **Emitter unit tests (TypeScript)**: `emitter/test/*.test.ts` (Vitest).
- **Generator unit tests (Python)**: `tests/unit/test_*.py` (pytest).
- **Spector mock-API tests (Python)**: `tests/mock_api/shared/` for both flavors, `tests/mock_api/azure/` for Azure-only tests, and `tests/mock_api/unbranded/` for unbranded-only tests.

Python unit tests also inherit the autouse Spector server fixture from `tests/conftest.py`. Spector must be able to start on `localhost:3000` even when an individual unit test does not send HTTP requests.

```bash
# TypeScript emitter unit tests
npm run test:emitter

# Restore all generated packages for both flavors before Python tests and checks
npm run regenerate

# Python generator unit tests
npm run test:generator -- --env=unittest

# Targeted Spector tests; --name is a pytest -k pattern here
npm run test:generator -- --flavor=azure --env=test --name=array

# Type and documentation checks on generated packages
npm run test:generator -- --env=mypy,pyright
npm run test:generator -- --env=lint
npm run test:generator -- --env=apiview,sphinx
```

The test runner accepts `test`, `lint`, `mypy`, `pyright`, `apiview`, `sphinx`, `docs`, `ci`, and `unittest` environments. `npm run ci` checks for tracked differences, runs emitter tests, and runs generated-package checks (`test`, `lint`, `mypy`, `pyright`, `apiview`, and `sphinx`). It does not run Python generator unit tests or generator type checks. Run `npm run test:generator -- --env=unittest` and `npm run typecheck` separately.

### Code Style and Linting

- Run linting: `npm run lint`
- Check Python generator types: `npm run typecheck`
- Format code: `npm run format`
- Check formatting without modifying files: `npm run format:check`

### Updating Emitter Option Documentation

The emitter options documentation is **auto-generated** — do not edit it by hand.

- The single source of truth is the option definitions in [`emitter/src/lib.ts`](./emitter/src/lib.ts). Update the `description` (and other schema fields) there.
- Running `npm run regen-docs` regenerates **both** targets from that source:
  - This package's [`README.md`](./README.md) (the `Emitter options` section).
  - The website reference docs under `website/src/content/docs/docs/emitters/clients/http-client-python/reference/`.

Because `regen-docs` reads the **compiled** emitter, always build first:

```bash
npm run build
npm run regen-docs
```

If you edit `lib.ts` but skip `npm run build`, `regen-docs` will regenerate from the stale `dist/` output and your changes won't appear.

### Debugging

- Use VS Code's TypeScript debugger with breakpoints in `emitter/src/` for emitter changes.
- Inspect the YAML code model before Python runs with `--option "@typespec/http-client-python.emit-yaml-only=true"`. This writes a `.tsp-codegen-*.json` pointer file in the emitter output directory, not the YAML itself. Open the YAML file at the pointer's `yamlPath`, under `os.tmpdir()/tsp-codegen/`.
- Inspect upstream TCGC output (`SdkPackage`) by compiling with `--emit @azure-tools/typespec-client-generator-core`.
- For generator changes, inspect enhanced YAML after preprocessing and the generated SDK files. Add Python breakpoints or temporary logging in the generator code used by the reproduction.
- To compile an external spec with the local emitter, pass `--emit <path-to-packages/http-client-python>` and prefix option keys with `@typespec/http-client-python.`.
- Omitting `flavor` does not guarantee unbranded output. A resolved root namespace containing `azure` (case-insensitive) selects Azure flavor, even if another flavor was requested. Otherwise, `flavor=azure` selects Azure and other values default to unbranded.
- Preserve the spec's namespace configuration. Avoid adding a `namespace` override unless needed for the reproduction; let TCGC resolve `@clientNamespace` decorators.

## Creating Pull Requests

### 1. Prepare Your PR

Before creating a pull request:

- [ ] Build and regenerate: `npm run build && npm run regenerate`
- [ ] Run Python generator unit tests: `npm run test:generator -- --env=unittest`
- [ ] Check Python generator types: `npm run typecheck`
- [ ] Run emitter tests and generated-package checks: `npm run ci`
- [ ] Ensure code is properly formatted: `npm run format`
- [ ] Ensure code is properly linted: `npm run lint`
- [ ] Add a changeset: `pnpm run change add` (from repo root)
- [ ] Update documentation if needed (if you changed emitter options in `lib.ts`, run `npm run build && npm run regen-docs` — see [Updating Emitter Option Documentation](#updating-emitter-option-documentation))

### 2. Create the PR

1. Push your branch to your fork or the main repository
2. Create a pull request to the [microsoft/typespec](https://github.com/microsoft/typespec) repository
3. Provide a clear description of your changes
4. Link any related issues

## Downstream Testing

This package (`@typespec/http-client-python`) is the **unbranded emitter**. It is wrapped by the **branded emitter** (`@azure-tools/typespec-python`), which lives in [Azure/typespec-azure](https://github.com/Azure/typespec-azure/tree/main/packages/typespec-python).

[`eng/scripts/ci/regenerate-common.ts`](./eng/scripts/ci/regenerate-common.ts) contains shared regeneration helpers, types, constants, and spec-specific options. Keep it byte-identical with the branded emitter's copy, which `typespec-python` updates through `pnpm sync`. Keep repository-specific paths, emitter names, command-line handling, and pipeline orchestration in each package's own [`eng/scripts/ci/regenerate.ts`](./eng/scripts/ci/regenerate.ts), passing repository-specific values through `RegenerateContext`.

### How CI Works

When you open a PR against this package:

1. **Unbranded emitter CI** runs automatically (build, lint, test, regenerate).
2. **Branded emitter CI** also runs automatically — it builds `@azure-tools/typespec-python` from [`Azure/typespec-azure`](https://github.com/Azure/typespec-azure/tree/main/packages/typespec-python) against your PR's version of `@typespec/http-client-python` to verify compatibility.

Both must pass before your PR can be merged.

## Release Process

The release process for `@typespec/http-client-python` follows these steps:

### 1. Version Bump

From the root of the TypeSpec repository, run:

```bash
pnpm chronus version --only @typespec/http-client-python --ignore-policies
```

This consumes all pending change files under `.chronus/changes/` for this package and bumps the version in `package.json` accordingly. Run `npm install` to update the `package-lock.json`.

### 2. Create a Release PR

Create a branch from the version bump commit, push it, and open a PR to `main`:

```bash
git checkout -b publish/python-release-<MM-DD>
git push origin publish/python-release-<MM-DD>
```

Then open a pull request targeting `main` (for example, via the GitHub UI or `gh pr create --base main`).

> **Note:** The branch **must** use the `publish/` prefix. This tells CI to skip certain checks (consistency, external-integration) and enables auto-publish on merge.

### 3. Merge and Publish

Once the release PR is reviewed and merged to `main`, the CI publish pipeline automatically:

1. Builds the package with the new version
2. Publishes the npm tarball to the public npm registry

No manual publish step is needed — merging the `publish/` branch triggers the release.

## Getting Help

- **Issues**: Report bugs or request features in the [TypeSpec repository issues](https://github.com/microsoft/typespec/issues)
- **Discussions**: Join conversations in [TypeSpec discussions](https://github.com/microsoft/typespec/discussions)
- **Documentation**: Check the [TypeSpec documentation](https://typespec.io/) for more information

## Code of Conduct

This project follows the [Microsoft Open Source Code of Conduct](https://opensource.microsoft.com/codeofconduct/). Please be respectful and inclusive in all interactions.

Thank you for contributing! 🎉
