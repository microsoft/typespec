import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { LogItem } from "../../src/log/logger.js";
import logger from "../../src/log/logger.js";

const mocks = vi.hoisted(() => ({
  resolveTypeSpecServer: vi.fn(),
  clients: [] as any[],
}));

vi.mock("vscode", () => {
  const vscode = {
    workspace: {
      workspaceFolders: [{ uri: { fsPath: "/work" } }],
      createFileSystemWatcher: () => ({ dispose: () => {} }),
      getConfiguration: () => ({ get: () => undefined }),
    },
    commands: { executeCommand: vi.fn() },
    RelativePattern: class {},
  };
  return { ...vscode, default: vscode };
});

vi.mock("vscode-languageclient/node", () => {
  class LanguageClient {
    /** The `showNotification` value every `error` call passed on to the base client. */
    errorCalls: { message: string; showNotification: unknown }[] = [];
    start = vi.fn(async () => {});
    restart = vi.fn(async () => {});
    stop = vi.fn(async () => {});
    needsStart = vi.fn(() => true);
    needsStop = vi.fn(() => false);
    onRequest = vi.fn();
    state = 1;
    constructor() {
      mocks.clients.push(this);
    }
    error(message: string, _data?: unknown, showNotification?: boolean | "force"): void {
      this.errorCalls.push({ message, showNotification });
    }
  }
  return {
    LanguageClient,
    CloseAction: { DoNotRestart: 1 },
    ErrorAction: { Continue: 1, Shutdown: 2 },
  };
});

vi.mock("../../src/tsp-executable-resolver.js", () => ({
  resolveTypeSpecServer: mocks.resolveTypeSpecServer,
}));
vi.mock("../../src/telemetry/telemetry-client.js", () => ({
  default: { logOperationDetailTelemetry: vi.fn() },
}));
vi.mock("../../src/lm/language-model.js", () => ({ sendLmChatRequest: vi.fn() }));

const { TspLanguageClient } = await import("../../src/tsp-language-client.js");

const pathIssue = "TypeSpec compiler was found, but neither 'node' nor 'tsp' is available in PATH.";
const launchError = "Launching server using command tsp failed. Error: spawn tsp ENOENT";

async function createClient(startupIssue?: string) {
  mocks.resolveTypeSpecServer.mockResolvedValue({
    executable: { command: "tsp", args: ["--server"] },
    startupIssue,
  });
  const context = { subscriptions: [] as unknown[] };
  const client = await TspLanguageClient.create("activity", context as any, {} as any);
  expect(client).toBeDefined();
  return { client: client!, lc: mocks.clients.at(-1) };
}

describe("TspLanguageClient launch failure reporting", () => {
  const listenerName = "tsp-language-client-test";
  let items: LogItem[];
  const popups = () => items.filter((i) => i.level === "error" && i.options?.showPopup);

  beforeEach(() => {
    items = [];
    mocks.clients.length = 0;
    logger.registerLogListener(listenerName, { Log: (item) => items.push(item) });
  });
  afterEach(() => logger.unregisterLogListener(listenerName));

  it("start() shows one popup with the resolver's diagnosis when the fallback can't launch", async () => {
    const { client, lc } = await createClient(pathIssue);
    lc.start.mockRejectedValue(launchError);

    await client.start("activity");

    expect(popups()).toHaveLength(1);
    expect(popups()[0].message).toBe(pathIssue);
  });

  it("start() shows the generic message when the resolver found no specific reason", async () => {
    const { client, lc } = await createClient();
    lc.start.mockRejectedValue(launchError);

    await client.start("activity");

    expect(popups()).toHaveLength(1);
    expect(popups()[0].message).toContain("TypeSpec server executable was not found: 'tsp'");
  });

  it("start() shows no popup when the fallback launches", async () => {
    const { client } = await createClient(pathIssue);

    await client.start("activity");

    expect(popups()).toHaveLength(0);
  });

  it("restart() shows one popup with the resolver's diagnosis when the server can't launch", async () => {
    const { client, lc } = await createClient(pathIssue);
    lc.start.mockRejectedValue(launchError);

    await client.restart();

    expect(popups()).toHaveLength(1);
    expect(popups()[0].message).toBe(pathIssue);
  });

  it("keeps the client's forced connection failure out of popups and leaves other errors alone", async () => {
    const { lc } = await createClient(pathIssue);

    lc.error("TypeSpec client: couldn't create connection to server.", undefined, "force");
    lc.error("TypeSpec server crashed", undefined, "force");

    expect(lc.errorCalls).toEqual([
      {
        message: "TypeSpec client: couldn't create connection to server.",
        showNotification: false,
      },
      { message: "TypeSpec server crashed", showNotification: "force" },
    ]);
  });
});
