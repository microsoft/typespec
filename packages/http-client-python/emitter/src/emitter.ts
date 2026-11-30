import { createSdkContext } from "@azure-tools/typespec-client-generator-core";
import type { EmitContext } from "@typespec/compiler";
import { emitFile, joinPaths, listServices, NoTarget } from "@typespec/compiler";
import pkgJson from "../../package.json" with { type: "json" };
import { emitCodeModel } from "./code-model.js";
import { BLOB_STORAGE_BASE_URL, PACKAGE_NAME, PYODIDE_VERSION } from "./constants.js";
import type { PythonEmitterOptions, PythonSdkContext } from "./lib.js";
import { reportDiagnostic } from "./lib.js";
import { runNodeEmit } from "./node-runner.js";
import type { PyodideInterface } from "./pyodide-loader.js";
import { loadPyodide } from "./pyodide-loader.js";
import { getRootNamespace, md2Rst } from "./utils.js";
import { dumpCodeModelToYaml } from "./yaml-utils.js";

function getBrowserAssetUrl(filename: string): string {
  return `${BLOB_STORAGE_BASE_URL}/${PACKAGE_NAME}/${pkgJson.version}/generator/dist/browser/${filename}`;
}

function isBrowserWheelManifest(manifest: unknown): manifest is { wheels: string[] } {
  return (
    typeof manifest === "object" &&
    manifest !== null &&
    "wheels" in manifest &&
    Array.isArray(manifest.wheels) &&
    manifest.wheels.length > 0 &&
    manifest.wheels.every(
      (name: unknown) => typeof name === "string" && /^[\w.+-]+\.whl$/.test(name),
    )
  );
}

function addDefaultOptions(sdkContext: PythonSdkContext) {
  const defaultOptions = {
    "package-version": "1.0.0b1",
    "generate-packaging-files": true,
    "validate-versioning": true,
    "clear-output-folder": false,
  };
  sdkContext.emitContext.options = {
    ...defaultOptions,
    ...sdkContext.emitContext.options,
  };
  const options = sdkContext.emitContext.options;
  options["enable-sse-reconnect"] ??= false;
  if (!options["package-name"]) {
    const namespace = getRootNamespace(sdkContext);
    const packageName = namespace.replace(/\./g, "-");
    options["package-name"] = packageName;
  }
  // Set flavor based on namespace or passed option
  if (getRootNamespace(sdkContext).toLowerCase().includes("azure")) {
    (options as any).flavor = "azure";
  } else if ((options as any).flavor !== "azure") {
    // Explicitly set unbranded flavor when not azure
    (options as any).flavor = "unbranded";
  }
}

async function createPythonSdkContext(
  context: EmitContext<PythonEmitterOptions>,
): Promise<PythonSdkContext> {
  const sdkContext = await createSdkContext<PythonEmitterOptions>(
    context,
    "@azure-tools/typespec-python",
    { convertDiscriminatedUnionsToModels: false },
  );
  context.program.reportDiagnostics(
    sdkContext.diagnostics.filter((diagnostic) => {
      if (diagnostic.code !== "@azure-tools/typespec-azure-core/union-enums-invalid-kind")
        return true;
      const union = [...sdkContext.__referencedTypeCache].find(
        ([raw]) => raw === diagnostic.target,
      )?.[1];
      if (
        union?.kind !== "union" ||
        union.discriminatedOptions?.envelope !== "none" ||
        union.baseType?.kind !== "model"
      ) {
        return true;
      }
      const base = union.baseType;
      return ![...union.variants.values()].every((variant) => {
        if (variant.kind !== "model") return false;
        for (let current = variant.baseModel; current; current = current.baseModel) {
          if (current === base) return true;
        }
        return false;
      });
    }),
  );
  return {
    ...sdkContext,
    __endpointPathParameters: [],
    __typesMap: new Map(),
    __simpleTypesMap: new Map(),
    __disableGenerationMap: new Set(),
    __discriminatedUnionBases: new Map(),
    __discriminatedUnionRoots: new Map(),
    __extraDiscriminatedUnionModels: [],
    __discriminatedUnionConflicts: new Set(),
    __discriminatedUnionConversionFailed: false,
  };
}

function walkThroughNodes(yamlMap: Record<string, any>): Record<string, any> {
  const stack = [yamlMap];
  const seen = new WeakSet();

  while (stack.length > 0) {
    const current = stack.pop();

    if (seen.has(current!)) {
      continue;
    }
    if (current !== undefined && current !== null) {
      seen.add(current);
    }

    if (Array.isArray(current)) {
      for (let i = 0; i < current.length; i++) {
        if (current[i] !== undefined && typeof current[i] === "object") {
          stack.push(current[i]);
        }
      }
    } else {
      for (const key in current) {
        if (key === "description" || key === "summary") {
          if (current[key] !== undefined) {
            current[key] = md2Rst(current[key]);
          }
        } else if (Array.isArray(current[key])) {
          stack.push(current[key]);
        } else if (current[key] !== undefined && typeof current[key] === "object") {
          stack.push(current[key]);
        }
      }
    }
  }

  return yamlMap;
}

const pyodideGenerationCode = `
async def main():
  import warnings
  with warnings.catch_warnings():
    from pygen import preprocess, codegen, black
  preprocess.PreProcessPlugin(output_folder=outputFolder, tsp_file=yamlFile, **commandArgs).process()
  codegen.CodeGenerator(output_folder=outputFolder, tsp_file=yamlFile, **commandArgs).process()
  black.BlackScriptPlugin(output_folder=outputFolder, **commandArgs).process()

await main()`;

async function runPyodideGeneration(
  pyodide: PyodideInterface,
  outputFolder: string,
  yamlFile: string,
  commandArgs: Record<string, string>,
) {
  const globals = pyodide.toPy({
    outputFolder,
    yamlFile,
    commandArgs,
  });

  await pyodide.runPythonAsync(pyodideGenerationCode, { globals });
}

async function copyPyodideOutputToHost(
  context: EmitContext<PythonEmitterOptions>,
  pyodide: PyodideInterface,
  memfsDir: string,
  relativeDir: string = "",
) {
  const entries = pyodide.FS.readdir(memfsDir).filter(
    (entry: string) => entry !== "." && entry !== "..",
  );

  for (const entry of entries) {
    const memfsPath = `${memfsDir}/${entry}`;
    const relativePath = relativeDir ? `${relativeDir}/${entry}` : entry;
    const stats = pyodide.FS.stat(memfsPath);

    if (pyodide.FS.isDir(stats.mode)) {
      await copyPyodideOutputToHost(context, pyodide, memfsPath, relativePath);
      continue;
    }

    const content = pyodide.FS.readFile(memfsPath, { encoding: "utf8" });
    await emitFile(context.program, {
      path: joinPaths(context.emitterOutputDir, relativePath),
      content,
    });
  }
}

export async function $onEmit(context: EmitContext<PythonEmitterOptions>) {
  try {
    await onEmitMain(context);
  } catch (error: any) {
    const errStackStart =
      "========================================= error stack start ================================================";
    const errStackEnd =
      "========================================= error stack end ================================================";
    const errStack = error.stack ? `\n${errStackStart}\n${error.stack}\n${errStackEnd}` : "";
    reportDiagnostic(context.program, {
      code: "unknown-error",
      target: NoTarget,
      format: { stack: errStack },
    });
  }
}

async function onEmitMain(context: EmitContext<PythonEmitterOptions>) {
  const program = context.program;
  const sdkContext = await createPythonSdkContext(context);

  addDefaultOptions(sdkContext);
  const yamlMap = emitCodeModel(sdkContext);
  if (sdkContext.__discriminatedUnionConversionFailed) {
    return;
  }
  const parsedYamlMap = walkThroughNodes(yamlMap);

  // Warn when no SDK clients are present, while still allowing model-only generation.
  if (sdkContext.sdkPackage.clients.length === 0) {
    reportDiagnostic(program, {
      code: "no-sdk-clients",
      target:
        listServices(program)[0]?.type ??
        sdkContext.sdkPackage.models[0]?.__raw ??
        program.getGlobalNamespaceType(),
    });
  }

  const resolvedOptions = sdkContext.emitContext.options;
  const commandArgs: Record<string, string> = {};
  if (resolvedOptions["packaging-files-config"]) {
    const keyValuePairs = Object.entries(resolvedOptions["packaging-files-config"]).map(
      ([key, value]) => {
        return `${key}:${value}`;
      },
    );
    commandArgs["packaging-files-config"] = keyValuePairs.join("|");
    resolvedOptions["packaging-files-config"] = undefined;
  }
  if (resolvedOptions["keep-pyproject-fields"]) {
    // Flatten the object of enabled fields into a comma-separated list for the generator.
    const enabledFields = Object.entries(resolvedOptions["keep-pyproject-fields"])
      .filter(([, value]) => value === true)
      .map(([key]) => key);
    commandArgs["keep-pyproject-fields"] = enabledFields.join(",");
    resolvedOptions["keep-pyproject-fields"] = undefined;
  }

  for (const [key, value] of Object.entries(resolvedOptions)) {
    if (key === "license" || key === "keep-pyproject-fields") continue; // skip license + keep-pyproject-fields since it is passed in codeModel
    commandArgs[key] = value;
  }
  if (resolvedOptions["generate-packaging-files"]) {
    commandArgs["package-mode"] = sdkContext.arm ? "azure-mgmt" : "azure-dataplane";
    commandArgs["keep-setup-py"] = resolvedOptions["keep-setup-py"] === true ? "true" : "false";
  }
  if (sdkContext.arm === true) {
    commandArgs["azure-arm"] = "true";
  }
  commandArgs["from-typespec"] = "true";
  commandArgs["models-mode"] = (resolvedOptions as any)["models-mode"] ?? "dpg";

  if (typeof window !== "undefined") {
    // Running in browser with Pyodide - fileURLToPath and other filesystem operations are browser-incompatible
    const pyodide = await getBrowserPyodide();

    if (!pyodide) {
      reportDiagnostic(program, {
        code: "browser-runtime-load-failed",
        target: NoTarget,
        format: { details: "" },
      });
      return;
    }

    const yamlFilePath = "/yaml/python-yaml-path.yaml";
    pyodide.FS.mkdirTree("/yaml");
    pyodide.FS.mkdirTree("/output");
    clearMemfsDirectory(pyodide, "/output");
    pyodide.FS.writeFile(yamlFilePath, dumpCodeModelToYaml(parsedYamlMap));

    await runPyodideGeneration(pyodide, "/output", yamlFilePath, commandArgs);
    await copyPyodideOutputToHost(context, pyodide, "/output");
  } else {
    await runNodeEmit({
      context,
      parsedYamlMap,
      commandArgs,
      resolvedOptions,
      runPyodideGeneration,
    });
  }
}

let browserPyodidePromise: Promise<PyodideInterface> | undefined;

/**
 * Boot the Pyodide runtime lazily, on the first browser emit.
 *
 * This must not happen when the module is imported: hosts like the TypeSpec playground import every
 * available emitter up front, and booting Pyodide downloads a full CPython WebAssembly runtime plus
 * its wheels (~10MB, ~290MB of resident memory). Doing that eagerly pushed the playground past the
 * per-tab memory budget on mobile browsers, which made the page fail to load.
 */
function getBrowserPyodide(): Promise<PyodideInterface> | null {
  if (typeof window === "undefined") {
    return null;
  }
  if (browserPyodidePromise === undefined) {
    browserPyodidePromise = setupPyodideCallBrowser().catch((error) => {
      // Clear the cached promise so a later emit can retry after a transient failure.
      browserPyodidePromise = undefined;
      throw error;
    });
  }
  return browserPyodidePromise;
}

function clearMemfsDirectory(pyodide: PyodideInterface, dir: string): void {
  const entries: string[] = pyodide.FS.readdir(dir).filter(
    (entry: string) => entry !== "." && entry !== "..",
  );
  for (const entry of entries) {
    const fullPath = `${dir}/${entry}`;
    const stats = pyodide.FS.stat(fullPath);
    if (pyodide.FS.isDir(stats.mode)) {
      clearMemfsDirectory(pyodide, fullPath);
      pyodide.FS.rmdir(fullPath);
    } else {
      pyodide.FS.unlink(fullPath);
    }
  }
}

async function setupPyodideCallBrowser() {
  const pyodide = await loadPyodide({
    indexURL: `https://cdn.jsdelivr.net/pyodide/v${PYODIDE_VERSION}/full/`,
  });

  // use default MEMFS for browser, since NODEFS is not supported
  pyodide.FS.mkdirTree("/generator");
  const response = await fetch(getBrowserAssetUrl("manifest.json"));
  if (!response.ok) {
    throw new Error(`Failed to load Python browser wheel manifest: HTTP ${response.status}`);
  }
  const manifest: unknown = await response.json();
  if (!isBrowserWheelManifest(manifest)) {
    throw new Error("Invalid Python browser wheel manifest.");
  }
  await loadBrowserPackages(pyodide, manifest.wheels.map(getBrowserAssetUrl));

  return pyodide;
}

async function loadBrowserPackages(pyodide: PyodideInterface, packages: string[]): Promise<void> {
  const errors: string[] = [];
  // loadPackage can report failed downloads through its callback without rejecting.
  await pyodide.loadPackage(packages, { errorCallback: (message) => errors.push(message) });
  if (errors.length > 0) {
    throw new Error(`Failed to load Python browser packages: ${errors.join("\n")}`);
  }
}
