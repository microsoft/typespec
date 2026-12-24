import type {
  CompilerOptions,
  CustomRequestName,
  InitProjectConfig,
  InitProjectContext,
  InitProjectTemplate,
  ServerInitializeResult,
} from "@typespec/compiler";
import type { InternalCompileResult } from "@typespec/compiler/internals";
import { inspect } from "util";
import type { ExtensionContext, LogOutputChannel } from "vscode";
import { commands, RelativePattern, workspace } from "vscode";
import type {
  CloseHandlerResult,
  ErrorHandlerResult,
  Executable,
  LanguageClientOptions,
  TextDocumentIdentifier,
} from "vscode-languageclient/node";
import { CloseAction, ErrorAction, LanguageClient } from "vscode-languageclient/node";
import { TspConfigFileName } from "./const.js";
import { sendLmChatRequest } from "./lm/language-model.js";
import logger from "./log/logger.js";
import {
  isConnectionFailureNotification,
  reportServerLaunchFailure,
} from "./server-launch-failure.js";
import telemetryClient from "./telemetry/telemetry-client.js";
import { resolveTypeSpecServer } from "./tsp-executable-resolver.js";
import type {
  LspClientCustomRequest_ChatComplete_Name,
  LspClientCustomRequest_ChatCompletion_Params,
} from "./types.js";
import { CommandName } from "./types.js";
import type { ExecOutput } from "./utils.js";
import {
  isWhitespaceStringOrUndefined,
  listParentFolder,
  spawnExecutionAndLogToOutput,
} from "./utils.js";

/**
 * The client reports "couldn't create connection to server" as a popup it forces. When the server
 * cannot be launched, {@link TspLanguageClient.start} already reports the failure with a more useful
 * message, so that one is kept in the output channel only.
 */
class TypeSpecLanguageClient extends LanguageClient {
  override error(message: string, data?: unknown, showNotification?: boolean | "force"): void {
    super.error(message, data, isConnectionFailureNotification(message) ? false : showNotification);
  }
}

export class TspLanguageClient {
  constructor(
    private client: LanguageClient,
    private exe: Executable,
    private startupIssue?: string,
  ) {}

  private initProjectContext?: InitProjectContext;

  get state() {
    return this.client.state;
  }

  get initializeResult(): ServerInitializeResult | undefined {
    return this.client.initializeResult as ServerInitializeResult;
  }

  async getInitProjectContext(): Promise<InitProjectContext | undefined> {
    if (this.initProjectContext) {
      return this.initProjectContext;
    }

    if (this.initializeResult?.customCapacities?.getInitProjectContext !== true) {
      logger.warning(
        "Get init project context is not supported by the current TypeSpec Compiler's LSP.",
      );
      return undefined;
    }
    const getInitProjectContextRequestName: CustomRequestName = "typespec/getInitProjectContext";
    try {
      this.initProjectContext = await this.client.sendRequest(getInitProjectContextRequestName);
      return this.initProjectContext;
    } catch (e) {
      logger.error("Unexpected error when getting init project context", [e]);
      return undefined;
    }
  }

  async validateInitProjectTemplate(template: InitProjectTemplate): Promise<boolean> {
    if (this.initializeResult?.customCapacities?.validateInitProjectTemplate !== true) {
      logger.warning(
        "Validate init project template is not supported by the current TypeSpec Compiler's LSP.",
      );
      return false;
    }
    const validateInitProjectTemplateRequestName: CustomRequestName =
      "typespec/validateInitProjectTemplate";
    try {
      return await this.client.sendRequest(validateInitProjectTemplateRequestName, { template });
    } catch (e) {
      logger.error("Unexpected error when validating init project template", [e]);
      return false;
    }
  }

  async initProject(config: InitProjectConfig): Promise<boolean> {
    if (this.initializeResult?.customCapacities?.initProject !== true) {
      logger.warning("Init project is not supported by the current TypeSpec Compiler's LSP.");
      return false;
    }
    const initProjectRequestName: CustomRequestName = "typespec/initProject";
    try {
      const result = await this.client.sendRequest(initProjectRequestName, { config });
      return result === true;
    } catch (e) {
      logger.error("Unexpected error when initializing project", [e]);
      return false;
    }
  }

  public async compileProject(
    doc: TextDocumentIdentifier,
    options?: CompilerOptions,
  ): Promise<InternalCompileResult | undefined> {
    const compileProjectRequestName: CustomRequestName = "typespec/internalCompile";
    try {
      if (this.initializeResult?.customCapacities?.internalCompile !== true) {
        logger.warning("Compile project is not supported by the current TypeSpec Compiler's LSP.");
        return undefined;
      }
      const result = await this.client.sendRequest<InternalCompileResult>(
        compileProjectRequestName,
        {
          doc: doc,
          options: { ...options, dryRun: false },
        },
      );
      return result;
    } catch (e) {
      logger.error("Unexpected error when compiling project", [e]);
      return undefined;
    }
  }

  async runCliCommand(args: string[], cwd: string): Promise<ExecOutput | undefined> {
    if (isWhitespaceStringOrUndefined(this.initializeResult?.compilerCliJsPath)) {
      logger.warning(
        `Failed to run cli command with args [${args.join(", ")}] because no compilerCliJsPath is provided by the server. Please consider upgrade TypeSpec Compiler.`,
      );
      return undefined;
    }
    try {
      const result = await spawnExecutionAndLogToOutput(
        "node",
        [this.initializeResult!.compilerCliJsPath!, ...args],
        cwd,
      );
      if (result.exitCode !== 0) {
        logger.error(
          `Cli command with args [${args.join(", ")}] finishes with non-zero exit code ${result.exitCode}. Please check previous log for details`,
          result.error ? [result.error] : [],
        );
      }
      return result;
    } catch (e) {
      logger.error(`Unexpected error when running Cli command with args [${args.join(", ")}]`, [e]);
      return undefined;
    }
  }

  async restart(): Promise<void> {
    try {
      if (this.client.needsStop()) {
        await this.client.restart();
        logger.info("TypeSpec server restarted");
      } else if (this.client.needsStart()) {
        await this.client.start();
        logger.info("TypeSpec server started");
      } else {
        logger.error(
          `Unexpected state when restarting TypeSpec server. state = ${this.client.state}.`,
        );
      }
    } catch (e) {
      // The client's own "couldn't create connection" popup is suppressed, so report launch
      // failures here as well; other errors are only logged, as before.
      if (!this.reportLaunchFailure(e)) {
        logger.error("Error restarting TypeSpec server", [e]);
      }
    }
  }

  async stop(): Promise<void> {
    try {
      if (this.client.needsStop()) {
        await this.client.stop();
        logger.info("TypeSpec server stopped");
      } else {
        logger.warning("TypeSpec server is already stopped");
      }
    } catch (e) {
      logger.error("Error stopping TypeSpec server", [e]);
    }
  }

  async start(activityId: string): Promise<void> {
    try {
      if (this.client.needsStart()) {
        // please be aware that this method would popup error notification in vscode directly
        await this.client.start();
        logger.info("TypeSpec server started");
      } else {
        logger.warning("TypeSpec server is already started");
      }
    } catch (e) {
      if (!this.reportLaunchFailure(e)) {
        logger.error("Unexpected error when starting TypeSpec server", [e], {
          showOutput: false,
          showPopup: true,
        });
      }
      telemetryClient.logOperationDetailTelemetry(activityId, {
        error: `Error when starting TypeSpec server: ${inspect(e)}`,
      });
    }
  }

  /** Reports `e` once if it is a failure to launch the server. Returns whether it was one. */
  private reportLaunchFailure(e: unknown): boolean {
    if (typeof e !== "string" || !e.startsWith("Launching server using command")) {
      return false;
    }
    const workspaceFolder = workspace.workspaceFolders?.[0]?.uri?.fsPath ?? "";
    reportServerLaunchFailure({
      command: this.exe.command,
      startupIssue: this.startupIssue,
      workspaceFolder,
    });
    logger.error("Error detail", [e]);
    return true;
  }

  async dispose(): Promise<void> {
    if (this.client) {
      await this.client.dispose();
    }
  }

  /**
   * resolve the tsp server location and create a tsp language client from it.
   * undefined will be returned if the tsp server location can't be resolved.
   */
  static async create(
    activityId: string,
    context: ExtensionContext,
    outputChannel: LogOutputChannel,
  ): Promise<TspLanguageClient | undefined> {
    const resolution = await resolveTypeSpecServer(activityId, context);
    if (!resolution) {
      return undefined;
    }
    const { executable: exe, startupIssue } = resolution;
    logger.debug("TypeSpec server resolved as ", [exe]);
    const watchers = [
      workspace.createFileSystemWatcher("**/*.tsp"),
      workspace.createFileSystemWatcher(`**/${TspConfigFileName}`),
      // please be aware that the vscode watch with '**' will honer the files.watcherExclude settings
      // so we won't get notification for those package.json under node_modules
      // if our customers exclude the node_modules folder in files.watcherExclude settings.
      workspace.createFileSystemWatcher("**/package.json"),
    ];
    for (const folder of workspace.workspaceFolders ?? []) {
      for (const p of listParentFolder(folder.uri.fsPath, false /*includeSelf*/)) {
        watchers.push(workspace.createFileSystemWatcher(new RelativePattern(p, "package.json")));
      }
    }
    watchers.forEach((w) => context.subscriptions.push(w));

    const options: LanguageClientOptions = {
      synchronize: {
        // Synchronize the setting section 'typespec' to the server
        // Migrating to the pull configuration model is tracked in https://github.com/microsoft/typespec/issues/11829
        // oxlint-disable-next-line typescript/no-deprecated
        configurationSection: "typespec",
        fileEvents: watchers,
      },
      documentSelector: [
        { scheme: "file", language: "typespec" },
        { scheme: "untitled", language: "typespec" },
        { scheme: "file", language: "yaml", pattern: `**/${TspConfigFileName}` },
      ],
      outputChannel,
      errorHandler: {
        error(error, message, count): ErrorHandlerResult {
          logger.error(`TypeSpec language server encountered an error: ${error.message ?? error}`, [
            message,
          ]);
          // Stop retrying after 3 errors to avoid infinite loops
          if (count && count >= 3) {
            return { action: ErrorAction.Shutdown };
          }
          return { action: ErrorAction.Continue };
        },
        closed(): CloseHandlerResult {
          logger.error(
            "TypeSpec language server stopped unexpectedly. Please restart the server.",
            [],
            {
              showPopup: true,
              popupButtonText: "Restart Server",
              onPopupButtonClicked: () => {
                void commands.executeCommand(CommandName.RestartServer, { forceRecreate: true });
              },
            },
          );
          // Do not automatically restart — prompt user to restart manually
          // to avoid infinite restart loops if the server keeps crashing
          return { action: CloseAction.DoNotRestart };
        },
      },
    };

    const name = "TypeSpec";
    const id = "typespec";
    const lc = new TypeSpecLanguageClient(id, name, { run: exe, debug: exe }, options);

    const sendLmChatRequestRequestName: LspClientCustomRequest_ChatComplete_Name =
      "custom/chatCompletion";
    lc.onRequest<string | undefined, unknown>(
      sendLmChatRequestRequestName,
      (params: LspClientCustomRequest_ChatCompletion_Params) =>
        sendLmChatRequest(params.messages, params.modelFamily, params.options, params.id),
    );

    return new TspLanguageClient(lc, exe, startupIssue);
  }

  async compileOpenApi3(
    mainTspFile: string,
    srcFolder: string,
    outputFolder: string,
  ): Promise<ExecOutput | undefined> {
    const result = await this.runCliCommand(
      [
        "compile",
        mainTspFile,
        "--emit=@typespec/openapi3",
        "--option",
        "@typespec/openapi3.file-type=json",
        "--option",
        `@typespec/openapi3.emitter-output-dir=${outputFolder}`,
      ],
      srcFolder,
    );
    return result;
  }
}
