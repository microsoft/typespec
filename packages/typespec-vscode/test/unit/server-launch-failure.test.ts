import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { LogItem } from "../../src/log/logger.js";
import logger from "../../src/log/logger.js";
import {
  getServerLaunchFailureMessage,
  isConnectionFailureNotification,
  reportServerLaunchFailure,
} from "../../src/server-launch-failure.js";

describe("reportServerLaunchFailure", () => {
  const listenerName = "server-launch-failure-test";
  let items: LogItem[];

  beforeEach(() => {
    items = [];
    logger.registerLogListener(listenerName, { Log: (item) => items.push(item) });
  });
  afterEach(() => logger.unregisterLogListener(listenerName));

  it("shows exactly one popup, with the specific reason when the resolver found one", () => {
    reportServerLaunchFailure({
      command: "tsp",
      startupIssue: "neither 'node' nor 'tsp' is available in PATH",
      workspaceFolder: "/work",
    });
    const popups = items.filter((i) => i.level === "error" && i.options?.showPopup);
    expect(popups).toHaveLength(1);
    expect(popups[0].message).toBe("neither 'node' nor 'tsp' is available in PATH");
  });

  it("falls back to the generic message without a specific reason", () => {
    reportServerLaunchFailure({ command: "node", workspaceFolder: "/work" });
    const popups = items.filter((i) => i.level === "error" && i.options?.showPopup);
    expect(popups).toHaveLength(1);
    expect(popups[0].message).toContain("TypeSpec server executable was not found: 'node'");
    expect(popups[0].message).toContain('("/work")');
  });
});

describe("getServerLaunchFailureMessage", () => {
  it("only mentions Node.js when the command is node", () => {
    const withNode = getServerLaunchFailureMessage({ command: "node", workspaceFolder: "/w" });
    const withTsp = getServerLaunchFailureMessage({ command: "tsp", workspaceFolder: "/w" });
    expect(withNode).toContain("Node.js is installed locally");
    expect(withTsp).not.toContain("Node.js is installed locally");
  });
});

describe("isConnectionFailureNotification", () => {
  it("matches the language client's own connection failure message", () => {
    expect(
      isConnectionFailureNotification("TypeSpec client: couldn't create connection to server."),
    ).toBe(true);
  });

  it("does not match other errors", () => {
    expect(isConnectionFailureNotification("TypeSpec server crashed")).toBe(false);
  });
});
