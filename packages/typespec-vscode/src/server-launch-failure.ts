import logger from "./log/logger.js";

/** The message the language client reports when it cannot spawn the server. */
const connectionFailureText = "couldn't create connection to server";

/**
 * The text shown when the server could not be launched: the specific reason the resolver found
 * (such as `node` missing from PATH) when there is one, otherwise the generic "not found" help.
 */
export function getServerLaunchFailureMessage(options: {
  command: string;
  startupIssue?: string;
  workspaceFolder: string;
}): string {
  if (options.startupIssue) {
    return options.startupIssue;
  }
  return [
    `TypeSpec server executable was not found: '${options.command}' is not found. Make sure either:`,
    options.command === "node" ? " - Node.js is installed locally and available in PATH." : "",
    ` - TypeSpec is installed locally at the root of this workspace ("${options.workspaceFolder}") or in a parent directory.`,
    " - TypeSpec is installed globally with `npm install -g @typespec/compiler'.",
    " - TypeSpec server path is configured with https://typespec.io/docs/introduction/editor/vscode/#configure.",
  ]
    .filter((m) => m.trim() !== "")
    .join("\n");
}

/** Tell the user, once, that the server could not be launched. */
export function reportServerLaunchFailure(options: {
  command: string;
  startupIssue?: string;
  workspaceFolder: string;
}): void {
  logger.error(getServerLaunchFailureMessage(options), [], { showOutput: false, showPopup: true });
}

/**
 * Whether a message from the language client is its own "couldn't create connection to server"
 * notification, which it always shows as a popup even though the extension reports the failure.
 */
export function isConnectionFailureNotification(message: string): boolean {
  return message.includes(connectionFailureText);
}
