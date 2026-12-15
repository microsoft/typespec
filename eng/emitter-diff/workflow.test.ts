import { readFileSync } from "node:fs";
import { join } from "node:path";
import { runInNewContext } from "node:vm";
import { describe, expect, it, vi } from "vitest";
import { parse } from "yaml";

interface Step {
  name?: string;
  uses?: string;
  if?: string;
  "continue-on-error"?: boolean;
  env?: Record<string, string>;
  with?: Record<string, unknown> & { script?: string };
}
interface Workflow {
  on: Record<string, unknown>;
  permissions: Record<string, string>;
  jobs: Record<string, { if?: string; permissions?: Record<string, string>; steps: Step[] }>;
}

function loadWorkflow(name: string): Workflow {
  return parse(
    readFileSync(new URL(`../../.github/workflows/${name}.yml`, import.meta.url), "utf8"),
  );
}

const producer = loadWorkflow("ci-emitter-diff-python");
function listener() {
  return loadWorkflow("ci-emitter-diff-python-commenter");
}

function fixture() {
  const run = {
    id: 123,
    run_attempt: 1,
    event: "pull_request",
    path: ".github/workflows/ci-emitter-diff-python.yml",
    conclusion: "success",
    head_sha: "abc123",
    head_branch: "feature",
    head_repository: { full_name: "contributor/typespec", owner: { login: "contributor" } },
  };
  const pr = {
    number: 42,
    state: "open",
    head: { sha: run.head_sha, ref: run.head_branch, repo: run.head_repository },
    base: { repo: { full_name: "microsoft/typespec" } },
  };
  const artifact = { id: 77, name: "emitter-diff-python-comment", expired: false };
  const payload = { body: "### Python emitter diff\nDiff summary: 1 file(s), +1 / -0" };
  const comments: { id: number; body: string; user: { login: string; type: string } }[] = [];
  const outputs: Record<string, string> = {};
  const env: Record<string, string> = { RUNNER_TEMP: "temp" };
  const github = {
    request: vi.fn(async (_route: string, _params: Record<string, unknown>) => ({
      data: { number: 5 } as { number?: unknown },
    })),
    rest: {
      pulls: { list: vi.fn(), get: vi.fn(async () => ({ data: pr })) },
      actions: { listWorkflowRunArtifacts: vi.fn() },
      issues: {
        listComments: vi.fn(),
        createComment: vi.fn(),
        updateComment: vi.fn(),
      },
    },
    paginate: vi.fn(async (method: unknown) => {
      if (method === github.rest.pulls.list) return [pr];
      if (method === github.rest.actions.listWorkflowRunArtifacts) return [artifact];
      if (method === github.rest.issues.listComments) return comments;
      throw new Error("Unexpected endpoint");
    }),
  };
  const core = {
    info: vi.fn(),
    warning: vi.fn(),
    setOutput: vi.fn((name: string, value: string) => (outputs[name] = String(value))),
  };
  const fs = {
    lstatSync: vi.fn((_file: string) => ({ isFile: (): boolean => true, size: 100 })),
    readFileSync: vi.fn((file: string) =>
      file.endsWith(".html") ? "<!doctype html><p>diff</p>" : JSON.stringify(payload),
    ),
  };
  const context = {
    repo: { owner: "microsoft", repo: "typespec" },
    payload: { workflow_run: run },
    serverUrl: "https://github.com",
  };
  async function execute(name: string) {
    const script = listener().jobs.commenter.steps.find((step) => step.name === name)?.with?.script;
    expect(script).toBeTypeOf("string");
    await runInNewContext(`(async () => { ${script} })()`, {
      github,
      context,
      core,
      process: { env: { ...env, PR_NUMBER: outputs.pr || "42" } },
      require: (name: string) => {
        if (name === "node:fs") return fs;
        if (name === "node:path") return { join };
        throw new Error(`Unexpected module: ${name}`);
      },
    });
  }
  return { run, pr, artifact, payload, comments, outputs, env, github, core, fs, execute };
}

it("keeps generation read-only and comments exclusively in the listener", () => {
  expect(producer.permissions).toEqual({ contents: "read" });
  expect(Object.keys(producer.jobs)).toEqual(["emitter-diff"]);
  const job = producer.jobs["emitter-diff"];
  expect(job.if).toBeUndefined();
  expect(job.permissions).toBeUndefined();
  expect(job.steps[0].with?.["persist-credentials"]).toBe(false);
  for (const name of ["Save comment artifact", "Upload comment artifact"]) {
    expect(job.steps.find((step) => step.name === name)?.if).toBe(
      "always() && github.event_name == 'pull_request'",
    );
  }
  expect(job.steps.find((step) => step.name === "Fail on tool error")?.if).toBe("always()");
  expect(listener().permissions).toEqual({ actions: "read", "pull-requests": "write" });
  expect(listener().on).toEqual({
    workflow_run: { workflows: ["python / emitter diff"], types: ["completed"] },
  });
  expect(listener().jobs.commenter.if).toBe("github.event.workflow_run.event == 'pull_request'");
  expect(
    listener().jobs.commenter.steps.every(
      (step) =>
        step.uses?.startsWith("actions/github-script@") ||
        step.uses?.startsWith("actions/download-artifact@"),
    ),
  ).toBe(true);
  const download = listener().jobs.commenter.steps.find(
    (step) => step.name === "Download comment artifact",
  );
  expect(download?.with?.["run-id"]).toBe("${{ github.event.workflow_run.id }}");
  expect(download?.with?.["artifact-ids"]).toBe("${{ steps.resolve.outputs.artifact }}");
  for (const name of ["Download comment artifact", "Post PR comment"]) {
    expect(listener().jobs.commenter.steps.find((step) => step.name === name)?.if).toBe(
      "steps.resolve.outputs.artifact != ''",
    );
  }
});

it.each(["0", "1", ""])("saves only comment text for producer status %s", async (status) => {
  const writeFileSync = vi.fn();
  const script = producer.jobs["emitter-diff"].steps.find(
    (step) => step.name === "Save comment artifact",
  )?.with?.script;
  expect(script).toBeTypeOf("string");
  await runInNewContext(`(async () => { ${script} })()`, {
    context: {
      repo: { owner: "microsoft", repo: "typespec" },
      serverUrl: "https://github.com",
      runId: 123,
    },
    process: {
      env: {
        RUNNER_TEMP: "temp",
        BASELINE: "gh:base",
        STATUS: status,
        SUMMARY: "Diff summary: 2 file(s), +2 / -1",
      },
    },
    require: (name: string) => {
      if (name === "node:fs") return { mkdirSync: vi.fn(), writeFileSync };
      if (name === "node:path") return { join };
      throw new Error(`Unexpected module: ${name}`);
    },
  });
  expect(writeFileSync).toHaveBeenCalledOnce();
  const payload = JSON.parse(writeFileSync.mock.calls[0][1]);
  expect(Object.keys(payload)).toEqual(["body"]);
  if (status !== "0") expect(payload.body).toContain("actions/runs/123");
  expect(payload.body).toContain(
    status === "0" ? "Diff summary: 2 file(s), +2 / -1" : "tool/build error",
  );
});

it("uploads the HTML report unzipped and relays it to the listener by ID", () => {
  const upload = producer.jobs["emitter-diff"].steps.find(
    (step) => step.name === "Upload HTML diff",
  );
  expect(upload?.with?.archive).toBe(false);
  const download = listener().jobs.commenter.steps.find(
    (step) => step.name === "Download HTML diff artifact",
  );
  expect(download?.["continue-on-error"]).toBe(true);
  expect(download?.with?.["run-id"]).toBe("${{ github.event.workflow_run.id }}");
  expect(download?.with?.["artifact-ids"]).toBe("${{ steps.resolve.outputs.html }}");
});

it.each(["pull_request", "workflow_dispatch"])("gates comment relay for %s", (event) => {
  const step = producer.jobs["emitter-diff"].steps.find(
    (step) => step.name === "Save comment artifact",
  );
  expect(runInNewContext(step!.if!, { always: () => true, github: { event_name: event } })).toBe(
    event === "pull_request",
  );
  expect(
    runInNewContext(listener().jobs.commenter.if!, {
      github: { event: { workflow_run: { event } } },
    }),
  ).toBe(event === "pull_request");
});

describe("trusted PR and artifact resolution", () => {
  it.each(["contributor", "microsoft"])(
    "resolves %s head repository without artifact targeting",
    async (owner) => {
      const f = fixture();
      f.run.head_repository.owner.login = owner;
      f.run.head_repository.full_name = `${owner}/typespec`;
      await f.execute("Resolve PR and artifact");
      expect(f.outputs).toEqual({ pr: "42", artifact: "77" });
      expect(f.github.paginate).toHaveBeenCalledWith(f.github.rest.pulls.list, {
        owner: "microsoft",
        repo: "typespec",
        state: "open",
        head: `${owner}:feature`,
        per_page: 100,
      });
    },
  );

  it.each(["head_sha", "head_branch"])("rejects missing trusted %s", async (field) => {
    const f = fixture();
    f.run[field as "head_sha" | "head_branch"] = "";
    await expect(f.execute("Resolve PR and artifact")).rejects.toThrow(/trusted head/);
  });

  it.each(["stale", "branch", "head-repo", "base-repo", "closed", "ambiguous", "no-match"])(
    "skips %s PRs",
    async (kind) => {
      const f = fixture();
      if (kind === "stale") f.pr.head.sha = "new-sha";
      if (kind === "branch") f.pr.head.ref = "other";
      if (kind === "head-repo") f.pr.head.repo = { ...f.pr.head.repo, full_name: "other/typespec" };
      if (kind === "base-repo") f.pr.base.repo.full_name = "other/typespec";
      if (kind === "closed") f.pr.state = "closed";
      if (kind === "ambiguous") f.github.paginate.mockResolvedValueOnce([f.pr, f.pr]);
      if (kind === "no-match") f.github.paginate.mockResolvedValueOnce([]);
      await f.execute("Resolve PR and artifact");
      expect(f.outputs).toEqual({});
      expect(f.core.info).toHaveBeenCalled();
    },
  );

  it("rejects a different workflow path", async () => {
    const f = fixture();
    f.run.path = ".github/workflows/other.yml";
    await expect(f.execute("Resolve PR and artifact")).rejects.toThrow(/workflow/);
  });

  it("skips cancellation explicitly", async () => {
    const f = fixture();
    f.run.conclusion = "cancelled";
    await f.execute("Resolve PR and artifact");
    expect(f.github.paginate).not.toHaveBeenCalled();
    expect(f.core.info).toHaveBeenCalled();
  });

  it.each(["success", "failure"])("handles missing artifact after %s", async (conclusion) => {
    const f = fixture();
    f.run.conclusion = conclusion;
    f.github.paginate.mockResolvedValueOnce([f.pr]).mockResolvedValueOnce([]);
    if (conclusion === "success") {
      await expect(f.execute("Resolve PR and artifact")).rejects.toThrow(/artifact/);
    } else {
      await f.execute("Resolve PR and artifact");
      expect(f.core.warning).toHaveBeenCalled();
      expect(f.outputs.artifact).toBeUndefined();
    }
  });

  it("surfaces API errors", async () => {
    const f = fixture();
    f.github.paginate.mockRejectedValueOnce(new Error("API unavailable"));
    await expect(f.execute("Resolve PR and artifact")).rejects.toThrow("API unavailable");
  });

  it.each(["expired", "duplicate"])("rejects %s artifacts", async (kind) => {
    const f = fixture();
    if (kind === "expired") f.artifact.expired = true;
    else
      f.github.paginate
        .mockResolvedValueOnce([f.pr])
        .mockResolvedValueOnce([f.artifact, f.artifact]);
    await expect(f.execute("Resolve PR and artifact")).rejects.toThrow(/artifact/);
  });

  it.each([
    ["one", 1, "88"],
    ["no", 0, undefined],
    ["duplicate", 2, undefined],
  ])("handles %s HTML diff artifact(s) without failing", async (_kind, count, expected) => {
    const f = fixture();
    const html = { id: 88, name: "emitter-diff.html", expired: false };
    f.github.paginate
      .mockResolvedValueOnce([f.pr])
      .mockResolvedValueOnce([f.artifact, ...Array(count).fill(html)]);
    await f.execute("Resolve PR and artifact");
    expect(f.outputs.artifact).toBe("77");
    expect(f.outputs.html).toBe(expected);
    if (!expected) expect(f.core.warning).toHaveBeenCalled();
  });
});

describe("HTML diff PR artifact", () => {
  it("publishes the HTML as a trusted-name PR artifact and links it", async () => {
    const f = fixture();
    f.env.HTML_ARTIFACT = "88";
    await f.execute("Post PR comment");
    expect(f.github.request).toHaveBeenCalledWith(
      "PUT /repos/{owner}/{repo}/pulls/{pull_number}/artifacts/{name}",
      expect.objectContaining({
        owner: "microsoft",
        repo: "typespec",
        pull_number: 42,
        name: "python-emitter-diff",
        type: "embedded_html",
        body: "<!doctype html><p>diff</p>",
        commit_oid: "abc123",
        headers: {
          accept: "application/vnd.github+json",
          "content-type": "application/json; charset=utf-8",
          "X-GitHub-Api-Version": "2026-03-10",
        },
      }),
    );
    const body = f.github.rest.issues.createComment.mock.calls[0][0].body as string;
    expect(body).toContain(
      "[View the HTML diff](https://github.com/microsoft/typespec/pull/42/artifacts/5)",
    );
  });

  it.each(["api-error", "oversize", "symlink", "invalid-utf8", "nul", "no-number"])(
    "falls back to the run link on %s",
    async (kind) => {
      const f = fixture();
      f.env.HTML_ARTIFACT = "88";
      if (kind === "api-error") f.github.request.mockRejectedValueOnce(new Error("Not Found"));
      if (kind === "no-number") f.github.request.mockResolvedValueOnce({ data: { number: "x" } });
      if (kind === "invalid-utf8" || kind === "nul") {
        const bad = kind === "nul" ? "<p>\0</p>" : "<p>\uFFFD</p>";
        const read = f.fs.readFileSync.getMockImplementation()!;
        f.fs.readFileSync.mockImplementation((file: string) =>
          file.endsWith(".html") ? bad : read(file),
        );
      }
      if (kind === "oversize" || kind === "symlink") {
        f.fs.lstatSync.mockImplementation((file: string) => ({
          isFile: () => kind !== "symlink" || !file.endsWith(".html"),
          size: kind === "oversize" && file.endsWith(".html") ? 10 * 1024 * 1024 + 1 : 100,
        }));
      }
      await f.execute("Post PR comment");
      const body = f.github.rest.issues.createComment.mock.calls[0][0].body as string;
      if (kind === "no-number") {
        expect(body).toContain("(https://github.com/microsoft/typespec/pull/42/artifacts)");
      } else {
        expect(f.core.warning).toHaveBeenCalled();
        expect(body).not.toContain("View the HTML diff");
        expect(body).toContain(
          "[workflow run](https://github.com/microsoft/typespec/actions/runs/123)",
        );
      }
      if (kind === "oversize" || kind === "symlink" || kind === "invalid-utf8" || kind === "nul")
        expect(f.github.request).not.toHaveBeenCalled();
    },
  );

  it("does not publish without an HTML artifact or to a changed PR", async () => {
    const f = fixture();
    await f.execute("Post PR comment");
    expect(f.github.request).not.toHaveBeenCalled();
    const g = fixture();
    g.env.HTML_ARTIFACT = "88";
    g.pr.head.sha = "new-sha";
    await g.execute("Post PR comment");
    expect(g.github.request).not.toHaveBeenCalled();
  });
});

describe("untrusted comment data", () => {
  it("creates a fixed-marker bot comment, ignoring artifact targeting fields", async () => {
    const f = fixture();
    f.fs.readFileSync.mockReturnValue(
      JSON.stringify({ ...f.payload, prNumber: 999, marker: "other" }),
    );
    await f.execute("Post PR comment");
    expect(f.github.rest.issues.createComment).toHaveBeenCalledWith({
      owner: "microsoft",
      repo: "typespec",
      issue_number: 42,
      body: expect.stringContaining(
        "<!-- emitter-diff-python -->\n<!-- emitter-diff-python-run: 123:1 -->",
      ),
    });
  });

  it("paginates and updates only the intended bot-owned marker", async () => {
    const f = fixture();
    f.comments.push(
      { id: 1, body: "<!-- emitter-diff-python -->", user: { login: "attacker", type: "User" } },
      { id: 2, body: "other comment", user: { login: "github-actions[bot]", type: "Bot" } },
      {
        id: 3,
        body: "<!-- emitter-diff-python -->\nold",
        user: { login: "github-actions[bot]", type: "Bot" },
      },
    );
    await f.execute("Post PR comment");
    expect(f.github.paginate).toHaveBeenCalledWith(f.github.rest.issues.listComments, {
      owner: "microsoft",
      repo: "typespec",
      issue_number: 42,
      per_page: 100,
    });
    expect(f.github.rest.issues.updateComment).toHaveBeenCalledWith(
      expect.objectContaining({ comment_id: 3 }),
    );
  });

  it.each(["malformed", "null", "number", "empty", "large-body", "large-file", "symlink"])(
    "rejects %s payload",
    async (kind) => {
      const f = fixture();
      if (kind === "malformed") f.fs.readFileSync.mockReturnValue("{");
      if (kind === "null") f.fs.readFileSync.mockReturnValue("null");
      if (kind === "number") f.fs.readFileSync.mockReturnValue('{"body":12}');
      if (kind === "empty") f.payload.body = " ";
      if (kind === "large-body") f.payload.body = "a".repeat(8001);
      if (kind === "large-file")
        f.fs.lstatSync.mockReturnValue({ isFile: () => true, size: 16385 });
      if (kind === "symlink") f.fs.lstatSync.mockReturnValue({ isFile: () => false, size: 100 });
      await expect(f.execute("Post PR comment")).rejects.toThrow();
      expect(f.github.rest.issues.createComment).not.toHaveBeenCalled();
      expect(f.github.rest.issues.updateComment).not.toHaveBeenCalled();
    },
  );

  it.each(["closed", "stale"])("rechecks %s PR immediately before writing", async (kind) => {
    const f = fixture();
    if (kind === "closed") f.pr.state = "closed";
    else f.pr.head.sha = "new-sha";
    await f.execute("Post PR comment");
    expect(f.github.rest.issues.createComment).not.toHaveBeenCalled();
    expect(f.core.info).toHaveBeenCalled();
  });

  it.each(["124:1", "123:2"])("does not overwrite newer run %s", async (stamp) => {
    const f = fixture();
    f.comments.push({
      id: 1,
      body: `<!-- emitter-diff-python -->\n<!-- emitter-diff-python-run: ${stamp} -->`,
      user: { login: "github-actions[bot]", type: "Bot" },
    });
    await f.execute("Post PR comment");
    expect(f.github.rest.issues.updateComment).not.toHaveBeenCalled();
    expect(f.github.rest.issues.createComment).not.toHaveBeenCalled();
    expect(f.core.info).toHaveBeenCalled();
  });

  it("rejects multiple bot-owned marker comments", async () => {
    const f = fixture();
    f.comments.push(
      ...[1, 2].map((id) => ({
        id,
        body: "<!-- emitter-diff-python -->\nold",
        user: { login: "github-actions[bot]", type: "Bot" },
      })),
    );
    await expect(f.execute("Post PR comment")).rejects.toThrow(/ambiguous/);
  });

  it("surfaces comment write failures", async () => {
    const f = fixture();
    f.github.rest.issues.createComment.mockRejectedValueOnce(new Error("Permission denied"));
    await expect(f.execute("Post PR comment")).rejects.toThrow("Permission denied");
  });
});
