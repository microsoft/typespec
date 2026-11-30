import type { MockApiDefinition, ScenarioMockApi } from "@typespec/spec-api";
import express, { type RequestHandler } from "express";
import { once } from "node:events";
import type { Server } from "node:http";
import { afterEach, describe, expect, it, vi } from "vitest";
import { serverTest } from "../src/actions/server-test.js";
import { MockApiApp } from "../src/app/app.js";
import { loadScenarioMockApis } from "../src/scenarios-resolver.js";

vi.mock("../src/scenarios-resolver.js", () => ({
  loadScenarioMockApis: vi.fn(),
}));
vi.mock("../src/coverage/common.js", () => ({
  getScenarioMetadata: vi.fn().mockResolvedValue({
    commit: "test",
    version: "1.0.0",
    packageName: "routing-tests",
  }),
}));
vi.mock("../src/coverage/coverage-tracker.js", () => ({
  CoverageTracker: class {
    setScenarios = vi.fn();
    trackEndpointResponse = vi.fn();
    computeCoverage = vi.fn();
  },
}));

let server: Server | undefined;
let baseUrl: string;

// Keep the real Express router and request processing, but own the listener for cleanup.
vi.mock("../src/server/index.js", () => ({
  MockApiServer: class {
    app = express();

    use(route: string, ...handlers: RequestHandler[]) {
      this.app.use(route, ...handlers);
    }

    async start() {
      server = this.app.listen(0, "127.0.0.1");
      await once(server, "listening");
      const address = server.address();
      if (!address || typeof address === "string") {
        throw new Error("Expected a TCP listener");
      }
      baseUrl = `http://127.0.0.1:${address.port}`;
      return address.port;
    }
  },
}));

afterEach(async () => {
  vi.restoreAllMocks();
  if (server) {
    const listener = server;
    server = undefined;
    await new Promise<void>((resolve, reject) =>
      listener.close((error) => (error ? reject(error) : resolve())),
    );
  }
});

async function start(apis: MockApiDefinition[]) {
  const scenarios: Record<string, ScenarioMockApi> = Object.fromEntries(
    apis.map((api, index) => [
      `Route_${index}`,
      { passCondition: "response-success", apis: [api] },
    ]),
  );
  vi.mocked(loadScenarioMockApis).mockResolvedValue(scenarios);
  await new MockApiApp({
    port: 0,
    scenarioPath: "routing-tests",
    coverageFile: "unused.json",
  }).start();
}

describe("mock API routing", () => {
  it("distinguishes literal colon actions without capturing other actions", async () => {
    await start([
      {
        kind: "MockApiDefinition",
        method: "post",
        uri: "/translations:start",
        uriMode: "literal",
        response: { status: 202, headers: { "operation-location": "/translations/status" } },
      },
      {
        kind: "MockApiDefinition",
        method: "post",
        uri: "/translations:start-with-path",
        uriMode: "literal",
        response: {
          status: 202,
          headers: { "operation-location": "/translations/operations/translation-456" },
        },
      },
    ]);

    const first = await fetch(`${baseUrl}/translations:start`, { method: "POST" });
    expect(first.headers.get("operation-location")).toBe("/translations/status");
    const second = await fetch(`${baseUrl}/translations:start-with-path`, { method: "POST" });
    expect(second.headers.get("operation-location")).toBe(
      "/translations/operations/translation-456",
    );
    expect((await fetch(`${baseUrl}/translations:other`, { method: "POST" })).status).toBe(404);
    expect((await fetch(`${baseUrl}/Translations:start`, { method: "POST" })).status).toBe(404);
    expect((await fetch(`${baseUrl}/translations:start/`, { method: "POST" })).status).toBe(404);
  });

  it("treats pattern metacharacters as literal characters when opted in", async () => {
    await start([
      {
        kind: "MockApiDefinition",
        method: "get",
        uri: "/actions/run(foo)+bar.$",
        uriMode: "literal",
        response: { status: 204 },
      },
    ]);

    expect((await fetch(`${baseUrl}/actions/run(foo)+bar.$?query=value`)).status).toBe(204);
    expect((await fetch(`${baseUrl}/actions/runfoooooobarX`)).status).toBe(404);
    expect((await fetch(`${baseUrl}/actions/run(foo)+bar.$/extra`)).status).toBe(404);
  });

  it.each([
    { uri: "/items/:id", path: "/items/123", params: { id: "123" } },
    { uri: "/files:extension", path: "/files.json", params: { extension: ".json" } },
    { uri: "/optional{/:id}", path: "/optional", params: {} },
    { uri: "/files/*path", path: "/files/a/b", params: { path: ["a", "b"] } },
    { uri: "/translations\\:start", path: "/translations:start", params: {} },
  ])("preserves Express pattern $uri without request.pathParams", async ({ uri, path, params }) => {
    await start([
      {
        kind: "MockApiDefinition",
        method: "get",
        uri,
        response: { status: 204 },
        handler: (request) => {
          expect(request.originalRequest.params).toEqual(params);
          return { status: 204 };
        },
      },
    ]);

    expect((await fetch(`${baseUrl}${path}`)).status).toBe(204);
  });
});

describe("server-test routing", () => {
  it("keeps literal URLs unchanged while still substituting Express test values", async () => {
    await start([
      {
        kind: "MockApiDefinition",
        method: "post",
        uri: "/translations:start",
        uriMode: "literal",
        request: {
          pathParams: { start: "not-a-parameter" },
          query: { mode: "fast" },
        },
        response: { status: 202 },
      },
      {
        kind: "MockApiDefinition",
        method: "post",
        uri: "/translations:start-with-path",
        uriMode: "literal",
        response: { status: 204 },
      },
      {
        kind: "MockApiDefinition",
        method: "get",
        uri: "/files:extension",
        request: { pathParams: { extension: ".json" } },
        response: { status: 204 },
      },
      {
        kind: "MockApiDefinition",
        method: "post",
        uri: "/jobs\\:analyze",
        response: { status: 204 },
      },
    ]);
    const fetchSpy = vi.spyOn(globalThis, "fetch");
    vi.spyOn(console, "log").mockImplementation(() => {});
    // Suppress the exit callback so the server-test command can run in-process.
    vi.spyOn(process.stdout, "write").mockReturnValue(true);
    const previousExitCode = process.exitCode;
    try {
      await serverTest("routing-tests", { baseUrl });
      expect(process.exitCode).toBe(0);
      expect(fetchSpy.mock.calls.map(([url]) => url)).toEqual([
        baseUrl,
        `${baseUrl}/translations:start?mode=fast`,
        `${baseUrl}/translations:start-with-path`,
        `${baseUrl}/files.json`,
        `${baseUrl}/jobs:analyze`,
      ]);
    } finally {
      process.exitCode = previousExitCode;
    }
  });
});
