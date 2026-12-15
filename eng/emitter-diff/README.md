# emitter-diff

A language-agnostic tool for **diffing the generated code produced by two versions of a
TypeSpec emitter**.

It runs the emitter's own regenerate command against a **baseline** source tree and a **head**
source tree, then shows the diff between the two generated outputs. Use it locally during
development and in CI on PRs.

The tool contains **zero language logic**. An emitter integrates by naming three things — its
regenerate command, the package directory to run it in, and the generated-code directory to diff —
either as flags or via a built-in `--emitter` preset.

## How it works

```text
   baseline tree ─► run <command> in <emitter-path> ─► snapshot <generated-code-path> ─┐
                                                                                        ├─► git diff ─► terminal / HTML
   head tree ─────► run <command> in <emitter-path> ─► snapshot <generated-code-path> ─┘
```

- A **source tree** is resolved for each side (`--baseline` / `--head`).
- The **`--command`** is run verbatim (tokenized to argv — no shell) inside
  `<tree>/<emitter-path>`. This is the emitter's _unmodified_ regenerate command; the tool does
  not reach into it.
- The `<emitter-path>/<generated-code-path>` subtree is snapshotted for each side and the
  two snapshots are diffed. `--generated-code-path` accepts **multiple roots** — an emitter that
  writes generated code to several directories (e.g. Go) passes a comma-separated list or repeats
  the flag; each root is snapshotted under its own relative path so outputs never collide.

Because the tool just runs a command, **any emitter with a regenerate script works** — no per-language
plugin code.

## Usage

```bash
# Using a built-in preset (fills in command + paths):
node eng/emitter-diff/src/cli.ts --emitter python --baseline gh:<sha>

# Fully explicit (no preset needed):
node eng/emitter-diff/src/cli.ts \
  --command "npm run regenerate" \
  --emitter-path packages/http-client-python \
  --generated-code-path tests/generated \
  --baseline gh:<sha>

# Multiple generated roots (e.g. Go writes several) — comma-separated (or repeat the flag):
node eng/emitter-diff/src/cli.ts \
  --command "npm run tspcompile" \
  --emitter-path packages/typespec-go \
  --generated-code-path test/http-specs,test/azure-http-specs \
  --baseline github:Azure/autorest.go@<sha>
```

> This tool is a set of plain `.ts` scripts — not an installed package. It runs through `node`
> (which executes TypeScript directly on the versions this repo supports), so there is nothing to
> build. Typecheck with `npx tsc -p eng/emitter-diff`.

> **Build your checkout first.** `--head` defaults to the current working tree, and the tool runs
> the regenerate command against it **as-is** — it never installs or builds your checkout (see
> [Command prep](#command-prep---setup)). Build the emitter for the head side before diffing; for
> **python** that's `npm run setup` in `packages/http-client-python` (builds the emitter and creates
> the venv `regenerate` requires). Only trees the tool fetches from GitHub are auto-prepared.

### Emitter config

| Flag                           | Meaning                                                                                                                                                                                                                                            |
| ------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `--emitter <name>`             | Built-in preset that fills in the three fields below.                                                                                                                                                                                              |
| `--command <cmd>`              | Regenerate command, run verbatim in `--emitter-path`.                                                                                                                                                                                              |
| `--emitter-path <path>`        | Package dir (relative to a tree root) to run the command in.                                                                                                                                                                                       |
| `--generated-code-path <path>` | Generated-code dir (relative to `--emitter-path`) to diff. Accepts **multiple roots** — comma-separated (`a,b`) or by repeating the flag — for an emitter with several generated roots (e.g. Go); each is snapshotted under its own relative path. |

A preset supplies all three; each flag still overrides the preset value. To onboard a new language,
add a row to `EMITTER_DEFAULTS` in `src/registry.ts` — or just pass the three flags directly and
skip `--emitter`.

### Refs

| Syntax                            | Meaning                              |
| --------------------------------- | ------------------------------------ |
| `local:/path` or `./path`         | a local source folder (run in place) |
| `github:owner/repo@<sha\|branch>` | a GitHub source at a ref             |
| `gh:<sha\|branch>`                | this repo (origin remote) at a ref   |

`--head` defaults to the **current working tree**. `--baseline` defaults to the `upstream` remote's
repo at its default branch, falling back to `origin` (e.g. `github:microsoft/typespec@main`).

### Command prep (`--setup`)

The `--command` is run **as-is** — it does not install deps or build. Instead, prep is handled by
**`--setup`**, which runs **only in a tree the tool freshly fetched from GitHub** (a `gh:`/`github:`
ref). The current working tree and user-provided `local:` paths are assumed already built and are
**never touched** (so setup never mutates your checkout or a prepared CI worktree).

- A **preset** supplies sensible setup defaults, so `--emitter python --baseline gh:main` installs +
  builds the fetched baseline automatically (python: `npm install --ignore-scripts` → `npm run setup`;
  typescript: `pnpm install` → `npm run build`).
- Override with one or more `--setup <cmd>` (each runs in order, in `<tree>/<emitter-path>`), or
  disable entirely with `--no-setup`.

Each `--setup` command — like `--command` — is tokenized to argv and run **without a shell**, so
multi-step pipelines (`&&`, `|`) are not supported; pass repeated `--setup` flags instead.

### Common options

By default the tool writes a **clickable HTML report** (`emitter-diff.html`) into the work dir and
prints a `file://` link to it.

- `--baseline <ref>` / `--head <ref>`: the two source trees to compare.
- `--setup <cmd>` (repeatable) / `--no-setup`: prep commands for freshly fetched GitHub trees.
- `--work-dir <dir>`: scratch dir for snapshots (default: a fresh temp dir).
- `--sequential`: regenerate baseline then head one after another instead of in parallel. Useful on
  a single machine where running both at once oversubscribes the CPU (each regenerate already fans
  out across cores) or trips generator races.
- `--ci`: disable the local baseline-output cache (intended for CI).
- `--html <file>`: write the rendered HTML report to this path.
- `--md <file>`: write a Markdown report (collapsible per-file `diff` blocks) to this path. Handy for
  a CI job summary (`$GITHUB_STEP_SUMMARY`) or a PR comment body.
- `--no-group`: render every file separately in the HTML/Markdown reports. By default, files that
  share the same change — the same added/removed lines, even when the surrounding generated code
  differs — are merged into a single collapsible group (with the shared diff shown once and every
  once and every affected file listed), so a repeated change across many generated files is reviewed
  once instead of N times.
- `--fail-on-diff`: exit non-zero when output differs (exit `2` = diff present, `1` = hard error).
- `-- <args>`: everything after `--` is appended to `--command` verbatim on **both** sides, so the
  diff stays apples-to-apples. Use it to regenerate only a subset of tests by forwarding the
  regenerate script's own filter flags.

### Regenerating a subset of tests

The tool doesn't define its own test-filter flags — it forwards `-- <args>` to each emitter's
regenerate command, which owns the filtering. For the **Python** emitter (`regenerate.ts`):

- `-n, --name <pattern>`: case-insensitive substring match on package name.
- `-f, --flavor <azure|unbranded>`: limit to one flavor.
- `-j, --jobs <n>`: parallel job count.

```sh
# Only the authentication packages, azure flavor
node ../../eng/emitter-diff/src/cli.ts --emitter python -- --name authentication --flavor azure

# Via the package script (first `--` is npm's, second is emitter-diff's passthrough separator)
npm run diff-spector-tests -- -- --name type/array
```

`--name` filters the spec set already bundled in the package's `node_modules`
(`@azure-tools/azure-http-specs` + `@typespec/http-specs`); it does not point the test set at an
arbitrary folder or ref. Other emitters expose their own filter flags — pass whatever their
regenerate command accepts.

## CI integration

`.github/workflows/ci-emitter-diff-<lang>.yml` runs on PRs that touch the language emitter or this
tool. The **baseline** is the base-branch commit the PR is based on (the `git merge-base` with the
target branch). Because the tool runs the regenerate command as-is, the workflow **prepares both
trees** (installs deps, builds the emitter, creates any venv) before invoking the tool, then:

- writes a **job summary** with the rendered diff,
- relays a short **sticky PR comment** (summary line + link to the HTML report) for fork and
  same-repository PRs,
- publishes the rendered **HTML report** to the PR's **Artifacts** tab as `python-emitter-diff`, and
- uploads the same report as an unzipped `emitter-diff.html` run artifact (`archive: false`).

**Informational:** the check **always passes unless the tool hits a real tool/build error** — a
generated-output diff does not fail the PR. CI runs the tool without `--fail-on-diff`, so a diff
still exits `0`; only a non-zero exit (a build/venv/generate failure) fails the job.

**Fork PR comments use an artifact relay.** The Python producer stays on `pull_request` with only
`contents: read` and checkout credentials not persisted. It uploads a small
**emitter-diff-python-comment** JSON artifact (retained for one day), including a failure message
if setup or generation fails. Fork runs may require maintainer approval under the repository's
Actions policy.

`.github/workflows/ci-emitter-diff-python-commenter.yml` listens for completed **python / emitter diff**
runs using `workflow_run`, with only `actions: read` and `pull-requests: write`. It never checks out,
builds, or executes PR code or downloaded scripts. The artifact supplies only bounded comment text;
the listener resolves exactly one open PR using the trusted run's head repository, branch, and SHA.
It ignores artifact PR numbers and markers, skips stale/closed/ambiguous PRs, and rechecks the current
head before posting. It paginates comments and updates only its fixed-marker, GitHub Actions bot-owned
comment. Per-branch serialization and a trusted run stamp prevent an older run overwriting a newer
comment.

**HTML diff as a PR artifact.** The listener also downloads the producer's `emitter-diff.html` run
artifact and treats it as untrusted data: it is never executed, only checked (regular, nonempty
file of at most 10 MiB) and sent as the body of
`PUT /repos/{owner}/{repo}/pulls/{pull_number}/artifacts/python-emitter-diff` with
`type: embedded_html` and `commit_oid` set to the trusted run's head SHA. Publishing under the same
name updates the existing artifact. This runs only after the same PR rechecks as the comment. The
comment's link line is written by the listener, not the artifact: it points at the published PR
artifact, or at the workflow run if the HTML is missing or publishing fails (a warning, not a
failure).

> [!NOTE]
> [Pull request artifacts](https://docs.github.com/en/pull-requests/reference/pull-request-artifacts)
> are in public preview. To see the **Artifacts** tab, each reviewer must enable
> **Pull Request Artifacts** under their profile's **Feature preview**.

Cancelled or skipped runs do not post comments. A failed run without a comment artifact produces
an explicit warning; missing artifacts from successful runs, malformed payloads, and API/download
errors fail the listener rather than silently reporting success.

To review a PR's diff, click **View the HTML diff** in the PR comment (or open the PR's
**Artifacts** tab). Otherwise open its **python / emitter diff** check and follow **Details** to the
workflow run: read the rendered diff in the job summary or click **emitter-diff.html** in the run's
**Artifacts** section (retained for seven days). Manual `workflow_dispatch` runs also produce
reports without posting PR comments or PR artifacts.

The listener must land on the repository's **default branch** before GitHub will trigger it.
An existing PR also needs a new producer run using the updated workflow revision; rerunning an old
run retains its original revision. After these workflow changes land, updating the PR branch from
its target branch and pushing starts a new run with the comment artifact. Local listener tests do
not establish that hosted fork commenting works before that default-branch activation.

## Adding a new language

Either add a preset row to `EMITTER_DEFAULTS` (`src/registry.ts`):

```ts
rust: {
  command: "npm run tspcompile",
  emitterPath: "packages/typespec-rust",
  generatedCodePath: "test/generated",
},
```

…or skip the preset entirely and pass `--command` / `--emitter-path` /
`--generated-code-path` directly. Either way, ensure each side's tree can actually run the
command (see **Command prep** above). The orchestrator, ref resolver, and diff engine need no
changes.

## Notes & limitations

- `--html` renders a self-contained, GitHub-style HTML report (inline CSS, no external requests).
  `--md` renders a Markdown report (collapsible per-file `diff` blocks) suitable for a CI job
  summary or PR comment. Both reports group files that share the same change into one block by
  default (`--no-group` to disable), so reviewing a repeated diff is a one-time effort. The diff
  itself is produced by `git diff --no-index`; the tool leans on only a couple of small repo dev
  dependencies (`execa`, `picocolors`) for process spawning and terminal coloring.
- For github refs (including fork repos), the resolver uses a detached, commit-keyed cached git
  worktree under the temp directory, created from an isolated cache repo (not from your active
  checkout). Repeated runs on the same commit reuse it.
- Spec inputs come from each side's own dependencies (e.g. `node_modules/@typespec/http-specs`).
  Spec versions rarely change, so any drift between baseline/head is treated as acceptable noise.
