import { readFileSync } from "node:fs";
import { join } from "node:path";
import { runInNewContext } from "node:vm";
import { describe, expect, it, vi } from "vitest";
import { parse } from "yaml";

interface Step {
  name?: string;
  uses?: string;
  if?: string;
  run?: string;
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
const publisher = loadWorkflow("ci-emitter-diff-python-publisher");
const producerStep = (name: string) =>
  producer.jobs["emitter-diff"].steps.find((step) => step.name === name);
const publisherStep = (name: string) =>
  publisher.jobs.publisher.steps.find((step) => step.name === name);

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
  const artifact = { id: 88, name: "emitter-diff.html", expired: false };
  const outputs: Record<string, string> = {};
  const github = {
    request: vi.fn(async (_route: string, _params: Record<string, unknown>) => ({
      data: { number: 5 } as { number?: unknown },
    })),
    rest: {
      pulls: { list: vi.fn(), get: vi.fn(async () => ({ data: pr })) },
      actions: { listWorkflowRunArtifacts: vi.fn() },
    },
    paginate: vi.fn(async (method: unknown) => {
      if (method === github.rest.pulls.list) return [pr];
      if (method === github.rest.actions.listWorkflowRunArtifacts) return [artifact];
      throw new Error("Unexpected endpoint");
    }),
  };
  const core = {
    info: vi.fn(),
    notice: vi.fn(),
    warning: vi.fn(),
    setOutput: vi.fn((name: string, value: string) => (outputs[name] = String(value))),
  };
  const fs = {
    lstatSync: vi.fn((_file: string) => ({ isFile: (): boolean => true, size: 100 })),
    readFileSync: vi.fn((_file: string) => "<!doctype html><p>diff</p>"),
  };
  const context = {
    repo: { owner: "microsoft", repo: "typespec" },
    payload: { workflow_run: run },
    serverUrl: "https://github.com",
  };
  async function execute(name: string) {
    const script = publisherStep(name)?.with?.script;
    expect(script).toBeTypeOf("string");
    await runInNewContext(`(async () => { ${script} })()`, {
      github,
      context,
      core,
      process: { env: { RUNNER_TEMP: "temp", PR_NUMBER: outputs.pr || "42" } },
      require: (name: string) => {
        if (name === "node:fs") return fs;
        if (name === "node:path") return { join };
        throw new Error(`Unexpected module: ${name}`);
      },
    });
  }
  return { run, pr, artifact, outputs, github, core, fs, execute };
}

describe("workflow shape", () => {
  it("keeps generation read-only and publishing exclusively in the listener", () => {
    expect(producer.permissions).toEqual({ contents: "read" });
    expect(Object.keys(producer.jobs)).toEqual(["emitter-diff"]);
    const job = producer.jobs["emitter-diff"];
    expect(job.if).toBeUndefined();
    expect(job.permissions).toBeUndefined();
    expect(job.steps[0].with?.["persist-credentials"]).toBe(false);
    expect(producerStep("Fail on tool error")?.if).toBe("always()");
    expect(publisher.permissions).toEqual({ actions: "read", "pull-requests": "write" });
    expect(publisher.on).toEqual({
      workflow_run: { workflows: ["python / emitter diff"], types: ["completed"] },
    });
    expect(
      publisher.jobs.publisher.steps.every(
        (step) =>
          step.uses?.startsWith("actions/github-script@") ||
          step.uses?.startsWith("actions/download-artifact@"),
      ),
    ).toBe(true);
  });

  it("has no PR comment relay", () => {
    const text = JSON.stringify([producer, publisher]);
    expect(text).not.toMatch(/comment/i);
    expect(text).not.toContain("issues.");
  });

  it.each(["pull_request", "workflow_dispatch"])("gates publishing for %s", (event) => {
    expect(
      runInNewContext(publisher.jobs.publisher.if!, {
        github: { event: { workflow_run: { event } } },
      }),
    ).toBe(event === "pull_request");
  });

  it("renders the job summary only for non-PR runs", () => {
    const step = producerStep("Run emitter diff");
    expect(step?.env?.EVENT_NAME).toBe("${{ github.event_name }}");
    const summary = step!.run!.split("\n").filter((line) => line.includes("GITHUB_STEP_SUMMARY"));
    expect(summary).toHaveLength(1);
    const guard = step!.run!.split("\n").find((line) => line.includes('"$EVENT_NAME"'));
    expect(guard).toContain('"$EVENT_NAME" != "pull_request"');
  });

  it("hands the unzipped HTML to the publisher by trusted run and artifact ID", () => {
    const upload = producerStep("Upload HTML diff");
    expect(upload?.if).toBe("always()");
    expect(upload?.with?.archive).toBe(false);
    const download = publisherStep("Download HTML diff artifact");
    expect(download?.["continue-on-error"]).toBeUndefined();
    expect(download?.with?.["run-id"]).toBe("${{ github.event.workflow_run.id }}");
    expect(download?.with?.["artifact-ids"]).toBe("${{ steps.resolve.outputs.html }}");
    for (const name of ["Download HTML diff artifact", "Publish PR artifact"]) {
      expect(publisherStep(name)?.if).toBe("steps.resolve.outputs.html != ''");
    }
  });
});

describe("trusted PR and artifact resolution", () => {
  const resolve = "Resolve PR and HTML artifact";

  it.each(["contributor", "microsoft"])(
    "resolves %s head repository from trusted run metadata",
    async (owner) => {
      const f = fixture();
      f.run.head_repository.owner.login = owner;
      f.run.head_repository.full_name = `${owner}/typespec`;
      await f.execute(resolve);
      expect(f.outputs).toEqual({ pr: "42", html: "88" });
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
    await expect(f.execute(resolve)).rejects.toThrow(/trusted head/);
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
      await f.execute(resolve);
      expect(f.outputs).toEqual({});
      expect(f.core.info).toHaveBeenCalled();
    },
  );

  it("rejects a different workflow path", async () => {
    const f = fixture();
    f.run.path = ".github/workflows/other.yml";
    await expect(f.execute(resolve)).rejects.toThrow(/workflow/);
  });

  it.each(["failure", "cancelled", "skipped"])("does not publish a %s producer run", async (c) => {
    const f = fixture();
    f.run.conclusion = c;
    await f.execute(resolve);
    expect(f.github.paginate).not.toHaveBeenCalled();
    expect(f.outputs).toEqual({});
    expect(f.core.info).toHaveBeenCalled();
  });

  it("surfaces API errors", async () => {
    const f = fixture();
    f.github.paginate.mockRejectedValueOnce(new Error("API unavailable"));
    await expect(f.execute(resolve)).rejects.toThrow("API unavailable");
  });

  it.each(["missing", "expired", "duplicate"])("fails on %s HTML artifact", async (kind) => {
    const f = fixture();
    if (kind === "expired") f.artifact.expired = true;
    if (kind === "missing")
      f.github.paginate.mockResolvedValueOnce([f.pr]).mockResolvedValueOnce([]);
    if (kind === "duplicate")
      f.github.paginate
        .mockResolvedValueOnce([f.pr])
        .mockResolvedValueOnce([f.artifact, f.artifact]);
    await expect(f.execute(resolve)).rejects.toThrow(/emitter-diff\.html/);
    expect(f.outputs).toEqual({});
  });
});

describe("publishing the PR artifact", () => {
  const publish = "Publish PR artifact";

  it("publishes the HTML under a trusted name tied to the head commit", async () => {
    const f = fixture();
    await f.execute(publish);
    expect(f.github.request).toHaveBeenCalledOnce();
    expect(f.github.request).toHaveBeenCalledWith(
      "PUT /repos/{owner}/{repo}/pulls/{pull_number}/artifacts/{name}",
      {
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
      },
    );
    expect(f.core.notice).toHaveBeenCalledWith(
      expect.stringContaining("https://github.com/microsoft/typespec/pull/42/artifacts/5"),
    );
  });

  it.each(["oversize", "empty-file", "symlink", "blank", "invalid-utf8", "nul"])(
    "fails without publishing on %s HTML",
    async (kind) => {
      const f = fixture();
      if (kind === "oversize")
        f.fs.lstatSync.mockReturnValue({ isFile: () => true, size: 10 * 1024 * 1024 + 1 });
      if (kind === "empty-file") f.fs.lstatSync.mockReturnValue({ isFile: () => true, size: 0 });
      if (kind === "symlink") f.fs.lstatSync.mockReturnValue({ isFile: () => false, size: 100 });
      if (kind === "blank") f.fs.readFileSync.mockReturnValue("  \n");
      if (kind === "invalid-utf8") f.fs.readFileSync.mockReturnValue("<p>\uFFFD</p>");
      if (kind === "nul") f.fs.readFileSync.mockReturnValue("<p>\0</p>");
      await expect(f.execute(publish)).rejects.toThrow(/HTML diff/);
      expect(f.github.request).not.toHaveBeenCalled();
    },
  );

  it.each(["closed", "stale", "retargeted"])(
    "rechecks a %s PR immediately before writing",
    async (kind) => {
      const f = fixture();
      if (kind === "closed") f.pr.state = "closed";
      if (kind === "stale") f.pr.head.sha = "new-sha";
      if (kind === "retargeted") f.pr.base.repo.full_name = "other/typespec";
      await f.execute(publish);
      expect(f.github.request).not.toHaveBeenCalled();
      expect(f.core.info).toHaveBeenCalled();
    },
  );

  it("rejects an invalid PR number", async () => {
    const f = fixture();
    f.outputs.pr = "not-a-number";
    await expect(f.execute(publish)).rejects.toThrow(/PR number/);
    expect(f.github.request).not.toHaveBeenCalled();
  });

  it("surfaces publish failures", async () => {
    const f = fixture();
    f.github.request.mockRejectedValueOnce(new Error("Resource not accessible by integration"));
    await expect(f.execute(publish)).rejects.toThrow("Resource not accessible");
  });
});
