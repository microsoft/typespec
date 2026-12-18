import yargs from "yargs";
import type { TemplateSource } from "../../init/template-source/index.js";
import { typespecVersion } from "../../manifest.js";
import { logDiagnostics } from "../diagnostics.js";
import { getTypeSpecEngine } from "../engine.js";
import { NodeHost } from "../node-host.js";
import type { CompilerHost, Diagnostic } from "../types.js";
import type {
  InstallVSCodeExtensionOptions,
  UninstallVSCodeExtensionOptions,
} from "./actions/vscode.js";
import type { CliCompilerHost } from "./types.js";
import type { CliHostArgs } from "./utils.js";
import {
  createCLICompilerHost,
  handleInternalCompilerError,
  logDiagnosticCount,
  withCliHostAndDiagnostics as withCliHostAndDiagnosticsBase,
  withCliHost as withCliHostBase,
} from "./utils.js";

/**
 * Intercept `tsp compile --emit <emitter> --help` to display emitter options.
 * Returns true if the interception was handled.
 */
async function handleCompileEmitHelp(argv: string[], baseHost: CompilerHost): Promise<boolean> {
  if (argv[0] !== "compile" || !argv.includes("--help")) {
    return false;
  }
  const emitIdx = argv.indexOf("--emit");
  if (emitIdx === -1 || emitIdx + 1 >= argv.length) {
    return false;
  }
  const emitterName = argv[emitIdx + 1];
  if (!emitterName || emitterName.startsWith("-")) {
    return false;
  }

  const host = createCLICompilerHost({ pretty: true }, baseHost);
  const { printEmitterOptionsAction } = await import("./actions/info/emitter-options.js");
  const diagnostics = await printEmitterOptionsAction(host, emitterName);
  if (diagnostics.length > 0) {
    logDiagnostics(diagnostics, host.logSink);
    logDiagnosticCount(diagnostics);
  }
  if (diagnostics.some((d) => d.severity === "error")) {
    process.exit(1);
  }
  return true;
}

/**
 * Run the TypeSpec CLI (`tsp`).
 *
 * @param options.baseHost {@link CompilerHost} that every CLI action's host is composed from.
 * Defaults to the real file-system {@link NodeHost}.
 * @param options.internalTemplateSource Source used for the built-in `tsp init` templates.
 * Defaults to reading the compiler's `templates/` directory off disk.
 * The standalone/self-contained CLI passes an in-memory source built from its bundled template assets.
 */
export async function runTypeSpecCli(
  options: { baseHost?: CompilerHost; internalTemplateSource?: TemplateSource } = {},
): Promise<void> {
  process.setSourceMapsEnabled(true);

  const baseHost = options.baseHost ?? NodeHost;

  process.on("unhandledRejection", (error: unknown) => {
    // eslint-disable-next-line no-console
    console.error("Unhandled promise rejection!");
    handleInternalCompilerError(error);
  });

  // Route any error that escapes the command handlers (e.g. yargs parsing or `--emit --help`) to the
  // internal-error reporter, so callers can `await runTypeSpecCli()` without their own catch.
  try {
    await runCli(baseHost, options.internalTemplateSource);
  } catch (error) {
    handleInternalCompilerError(error);
  }
}

/**
 * Build and run the `tsp` command line, composing every action's host from `baseHost`.
 */
async function runCli(
  baseHost: CompilerHost,
  internalTemplateSource?: TemplateSource,
): Promise<void> {
  const withCliHost = <T extends CliHostArgs>(
    fn: (host: CliCompilerHost, args: T) => Promise<void>,
  ) => withCliHostBase<T>(baseHost, fn);
  const withCliHostAndDiagnostics = <T extends CliHostArgs>(
    fn: (host: CliCompilerHost, args: T) => readonly Diagnostic[] | Promise<readonly Diagnostic[]>,
  ) => withCliHostAndDiagnosticsBase<T>(baseHost, fn);

  const argv = process.argv.slice(2);

  // Handle `tsp compile --emit <emitter> --help` early before yargs intercepts --help
  if (await handleCompileEmitHelp(argv, baseHost)) {
    return;
  }

  await yargs(argv)
    .scriptName("tsp")
    .help()
    .strict()
    .parserConfiguration({
      "greedy-arrays": false,
      "boolean-negation": false,
    })
    .option("trace", {
      type: "array",
      string: true,
      describe: "List of areas that should have the trace shown. e.g. `import-resolution.*`",
    })
    .option("debug", {
      type: "boolean",
      description: `Enable all tracing. Same as --trace='*'`,
      default: false,
    })
    .option("pretty", {
      type: "boolean",
      description:
        "Enable color and formatting in TypeSpec's output to make compiler errors easier to read.",
      default: true,
    })
    .command(
      "compile <path>",
      "Compile TypeSpec source.",
      (cmd) => {
        return cmd
          .positional("path", {
            description: "The path to the main.tsp file or directory containing main.tsp.",
            type: "string",
            demandOption: true,
          })
          .option("output-dir", {
            type: "string",
            describe:
              "The output path for generated artifacts.  If it does not exist, it will be created.",
          })
          .option("options", {
            type: "array",
            alias: "option",
            string: true,
            describe:
              "Key/value pairs that can be used to set emitter options. The format is '<emitterName>.<key>=<value>'. This parameter can be used multiple times to add more options.",
          })
          .option("nostdlib", {
            type: "boolean",
            default: false,
            describe: "Don't load the TypeSpec standard library.",
          })
          .option("import", {
            type: "array",
            string: true,
            describe:
              "Additional imports to include.  This parameter can be used multiple times to add more imports.",
          })
          .option("watch", {
            type: "boolean",
            default: false,
            describe: "Watch project files for changes and recompile.",
          })
          .option("stats", {
            type: "boolean",
            default: false,
            describe: "Print statistics about the compilation.",
          })
          .option("emit", {
            type: "array",
            string: true,
            describe:
              "Name of the emitters. Use `tsp info <emitter>` to see available emitter options.",
          })
          .option("list-files", {
            type: "boolean",
            default: false,
            describe: "List paths of emitted files.",
          })

          .option("config", {
            type: "string",
            describe:
              "The path to a TypeSpec config YAML file or a folder that contains a 'tspconfig.yaml' file.",
          })
          .option("warn-as-error", {
            type: "boolean",
            describe: "Treat warnings as errors and return non-zero exit code if there are any.",
          })
          .option("no-emit", {
            type: "boolean",
            describe: "Do not run any emitters.",
          })
          .option("no-linter", {
            type: "boolean",
            describe: "Disable all linter rules for this compilation.",
          })
          .option("linter-ruleset", {
            type: "array",
            string: true,
            requiresArg: true,
            describe:
              "Replace configured linter rulesets. Accepts a library ruleset or file:<path>. Can be repeated.",
          })
          .option("linter-rule", {
            type: "array",
            string: true,
            requiresArg: true,
            describe:
              "Override a linter rule using <rule>=true, false, or a JSON options object. Can be repeated.",
          })
          .option("dry-run", {
            type: "boolean",
            describe:
              "Run emitters but do not emit any output. (Only run emitters supporting this feature)",
          })
          .option("ignore-deprecated", {
            type: "boolean",
            default: false,
            describe: "Suppresses all `deprecated` diagnostics.",
          })
          .option("arg", {
            type: "array",
            alias: "args",
            string: true,
            describe: "Key/value of arguments that are used in the configuration.",
          });
      },
      withCliHost(async (host, args) => {
        const { compileAction } = await import("./actions/compile/compile.js");
        return compileAction(host, args);
      }),
    )
    .command("code", "Manage VS Code Extension.", (cmd) => {
      return cmd
        .demandCommand(1, "No command specified.")
        .option("insiders", {
          type: "boolean",
          description: "Use VS Code Insiders",
          default: false,
        })
        .command(
          "install",
          "Install VS Code Extension",
          () => {},
          withCliHostAndDiagnostics<CliHostArgs & InstallVSCodeExtensionOptions>(
            async (host, args) => {
              const { installVSCodeExtension } = await import("./actions/vscode.js");
              return installVSCodeExtension(host, args);
            },
          ),
          [],
          "Install the extension from the Visual Studio Marketplace instead.",
        )
        .command(
          "uninstall",
          "Uninstall VS Code Extension",
          () => {},
          withCliHostAndDiagnostics<CliHostArgs & UninstallVSCodeExtensionOptions>(
            async (host, args) => {
              const { uninstallVSCodeExtension } = await import("./actions/vscode.js");
              return uninstallVSCodeExtension(host, args);
            },
          ),
          [],
          "Uninstall the extension from VS Code directly instead.",
        );
    })
    .command("vs", "Manage Visual Studio Extension.", (cmd) => {
      return cmd
        .demandCommand(1, "No command specified")
        .command(
          "install",
          "Install Visual Studio Extension.",
          () => {},
          withCliHostAndDiagnostics(async (host) => {
            const { installVSExtension } = await import("./actions/vs.js");
            return installVSExtension(host);
          }),
          [],
          "Install the extension from the Visual Studio Marketplace instead.",
        )
        .command(
          "uninstall",
          "Uninstall VS Extension",
          () => {},
          withCliHostAndDiagnostics(async (host) => {
            const { uninstallVSExtension } = await import("./actions/vs.js");
            return uninstallVSExtension(host);
          }),
          [],
          "Uninstall the extension from Visual Studio directly instead.",
        );
    })
    .command(
      "format <include...>",
      "Format given list of TypeSpec files.",
      (cmd) => {
        return cmd
          .positional("include", {
            description: "Wildcard pattern of the list of files.",
            type: "string",
            array: true,
            demandOption: true,
          })
          .option("exclude", {
            alias: "x",
            type: "string",
            array: true,
            describe: "Pattern to exclude",
          })
          .option("check", {
            alias: "c",
            type: "boolean",
            describe: "Verify the files are formatted.",
          });
      },
      withCliHost(async (host, args) => {
        const { formatAction } = await import("./actions/format.js");
        return formatAction(host, args);
      }),
    )
    .command(
      "init [templatesUrl]",
      "Create a new TypeSpec project.",
      (cmd) =>
        cmd
          .positional("templatesUrl", {
            description:
              "Url of the initialization template. WARNING: Downloading or using an untrusted template may contain malicious packages that can compromise your system and data. Proceed with caution and verify the source.",
            type: "string",
          })
          .option("template", {
            type: "string",
            description: "Name of the template to use",
          })
          .option("no-prompt", {
            description:
              "Automatically accept all prompts unless a prompt is required and doesn't have a default value.",
            type: "boolean",
            default: false,
            alias: "y",
          })
          .option("project-name", {
            description: "Name of the project",
            type: "string",
          })
          .option("arg", {
            type: "array",
            alias: "args",
            string: true,
            describe: "Key/value of arguments that are used in the configuration.",
          })
          .option("template-emitters", {
            description:
              "Emitters to include in the project. Emitters not specified by the template will be ignored. Default emitters are always included.",
            type: "array",
            string: true,
          })
          .option("output-dir", {
            type: "string",
            describe: "The output path for generated artifacts. It must already exist.",
          }),
      withCliHostAndDiagnostics(async (host, args) => {
        const { initAction } = await import("./actions/init.js");
        return initAction(host, {
          ...args,
          emitters: args["template-emitters"],
          outputDir: args["output-dir"],
          internalTemplateSource,
        });
      }),
    )
    .command(
      "install",
      "Install TypeSpec dependencies",
      (cmd) =>
        cmd.option("save-package-manager", {
          type: "boolean",
          description: "Update the packageManager field with the package manger version and hash",
        }),
      withCliHostAndDiagnostics(async (host, args) => {
        const { installTypeSpecDependencies } = await import("../../install/install.js");
        return installTypeSpecDependencies(host, {
          directory: process.cwd(),
          savePackageManager: args["save-package-manager"],
        });
      }),
    )
    .command(
      "info [emitter]",
      "Show information about the current TypeSpec compiler, compiler features, or a specific emitter.",
      (cmd) => {
        return cmd.positional("emitter", {
          description: "The emitter package name to show options for, or 'features'.",
          type: "string",
        });
      },
      withCliHostAndDiagnostics(async (host, args) => {
        const { printInfoAction } = await import("./actions/info.js");
        return printInfoAction(host, { emitter: args.emitter });
      }),
    )
    .version(getTypeSpecEngine() === "tsp" ? `${typespecVersion} standalone` : typespecVersion)
    .demandCommand(1, "You must use one of the supported commands.").argv;
}
