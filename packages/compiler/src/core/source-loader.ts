import { loadTypeSpecConfigForPath } from "../config/config-loader.js";
import type { ModuleResolutionResult, ResolvedModule } from "../module-resolver/index.js";
import { resolveModule, ResolveModuleError } from "../module-resolver/index.js";
import type { PackageJson } from "../types/package-json.js";
import { DuplicateTracker } from "../utils/duplicate-tracker.js";
import { doIO } from "../utils/io.js";
import { deepEquals, resolveTspMain } from "../utils/misc.js";
import { compilerAssert, createDiagnosticCollector } from "./diagnostics.js";
import { resolveTypeSpecEntrypointForDir } from "./entrypoint-resolution.js";
import { createDiagnostic } from "./messages.js";
import { createResolveModuleHost } from "./module-host.js";
import { isImportStatement, parse } from "./parser.js";
import { getDirectoryPath, resolvePath } from "./path-utils.js";
import { createSourceFile } from "./source-file.js";
import type {
  DiagnosticTarget,
  ModuleLibraryMetadata,
  ParseOptions,
  SourceFile,
  Tracer,
} from "./types.js";
import {
  ModifierFlags,
  NodeFlags,
  NoTarget,
  SyntaxKind,
  type CompilerHost,
  type Diagnostic,
  type JsSourceFileNode,
  type LocationContext,
  type TypeSpecScriptNode,
} from "./types.js";

export interface SourceResolution {
  /** TypeSpec source files */
  readonly sourceFiles: Map<string, TypeSpecScriptNode>;

  /** Javascript source files(Entrypoint only) */
  readonly jsSourceFiles: Map<string, JsSourceFileNode>;

  readonly locationContexts: WeakMap<SourceFile, LocationContext>;
  readonly loadedLibraries: Map<string, TypeSpecLibraryReference>;

  /** List of imports that were marked as external and not loaded. */
  readonly externals: string[];

  readonly diagnostics: readonly Diagnostic[];
}

interface TypeSpecLibraryReference {
  path: string;
  manifest: PackageJson;
}

export interface LoadSourceOptions {
  readonly parseOptions?: ParseOptions;
  readonly tracer?: Tracer;
  getCachedScript?: (file: SourceFile) => TypeSpecScriptNode | undefined;
  /**
   * List or callback to determine if a module is external and should not be loaded.
   */
  externals?: string[] | ((path: string) => boolean);
}

export interface SourceLoader {
  importFile(
    path: string,
    diagnosticTarget: DiagnosticTarget | typeof NoTarget,
    locationContext?: LocationContext,
    kind?: "import" | "entrypoint",
  ): Promise<void>;
  importPath(
    path: string,
    target: DiagnosticTarget | typeof NoTarget,
    relativeTo: string,
    locationContext?: LocationContext,
  ): Promise<void>;
  readonly resolution: SourceResolution;
}

/**
 * Create a TypeSpec source loader. This will be able to resolve and load TypeSpec and JS files.
 * @param host Compiler host
 * @param options Loading options
 */
export async function createSourceLoader(
  host: CompilerHost,
  options?: LoadSourceOptions,
): Promise<SourceLoader> {
  const diagnostics = createDiagnosticCollector();
  const tracer = options?.tracer;
  const seenSourceFiles = new Set<string>();
  const sourceFileLocationContexts = new WeakMap<SourceFile, LocationContext>();
  const sourceFiles = new Map<string, TypeSpecScriptNode>();
  const jsSourceFiles = new Map<string, JsSourceFileNode>();
  const loadedLibraries = new Map<string, TypeSpecLibraryReference>();
  const externals: string[] = [];
  // Cache of resolved feature lists from each library's own tspconfig.yaml, keyed by the
  // library root directory, to avoid re-reading the config for every import of the library.
  const libraryFeaturesCache = new Map<string, readonly string[] | undefined>();
  // Every import of a library walks and resolves the same directories again. Query each path only
  // once for as long as this loader lives.
  const resolveModuleHost = createResolveModuleHost(host);
  resolveModuleHost.realpath = memoize(resolveModuleHost.realpath);
  resolveModuleHost.stat = memoize(resolveModuleHost.stat);

  const externalsOpts = options?.externals;
  const isExternal = externalsOpts
    ? typeof externalsOpts === "function"
      ? externalsOpts
      : (x: string) => externalsOpts.includes(x)
    : () => false;

  async function importFile(
    path: string,
    diagnosticTarget: DiagnosticTarget | typeof NoTarget,
    locationContext: LocationContext = { type: "project" },
    kind: "import" | "entrypoint" = "import",
  ) {
    const sourceFileKind = host.getSourceFileKind(path);

    switch (sourceFileKind) {
      case "js":
        await importJsFile(path, locationContext, diagnosticTarget);
        break;
      case "typespec":
        await loadTypeSpecFile(path, locationContext, diagnosticTarget);
        break;
      default:
        diagnostics.add(
          createDiagnostic({
            code: kind === "import" ? "invalid-import" : "invalid-main",
            target: NoTarget,
          }),
        );
    }
  }

  return {
    importFile,
    importPath,
    resolution: {
      sourceFiles,
      jsSourceFiles,
      locationContexts: sourceFileLocationContexts,
      loadedLibraries: loadedLibraries,
      diagnostics: diagnostics.diagnostics,
      externals,
    },
  };

  async function loadTypeSpecFile(
    path: string,
    locationContext: LocationContext,
    diagnosticTarget: DiagnosticTarget | typeof NoTarget,
  ) {
    if (seenSourceFiles.has(path)) {
      return;
    }
    seenSourceFiles.add(path);

    const file = await doIO(host.readFile, path, (x) => diagnostics.add(x), {
      diagnosticTarget,
    });

    if (file) {
      sourceFileLocationContexts.set(file, locationContext);
      await loadTypeSpecScript(file);
    }
  }

  async function loadTypeSpecScript(file: SourceFile): Promise<TypeSpecScriptNode> {
    // This is not a diagnostic because the compiler should never reuse the same path.
    // It's the caller's responsibility to use unique paths.
    if (sourceFiles.has(file.path)) {
      throw new RangeError("Duplicate script path: " + file.path);
    }

    const script = parseOrReuse(file);
    for (const diagnostic of script.parseDiagnostics) {
      diagnostics.add(diagnostic);
    }

    sourceFiles.set(file.path, script);
    await loadScriptImports(script);
    return script;
  }

  function parseOrReuse(file: SourceFile): TypeSpecScriptNode {
    if (options?.getCachedScript) {
      const old = options.getCachedScript(file);
      if (old?.file === file && deepEquals(old.parseOptions, options.parseOptions)) {
        return old;
      }
    }
    const script = parse(file, options?.parseOptions);
    host.parseCache?.set(file, script);
    return script;
  }

  async function loadScriptImports(file: TypeSpecScriptNode) {
    const basedir = getDirectoryPath(file.file.path);
    const importStatements = file.statements.filter(isImportStatement);
    const duplicateTracker = new DuplicateTracker<string, DiagnosticTarget>();
    const imports: Array<{ path: string; target: DiagnosticTarget | typeof NoTarget }> = [];

    for (const stmt of importStatements) {
      const importPath = stmt.path.value;

      // Check for self-import: resolve relative paths and compare with file's own path
      if (importPath.startsWith(".")) {
        const resolved = resolvePath(basedir, importPath);
        if (resolved === file.file.path) {
          diagnostics.add(
            createDiagnostic({
              code: "self-import",
              target: stmt,
            }),
          );
          continue;
        }
      }

      duplicateTracker.track(importPath, stmt);
      imports.push({ path: importPath, target: stmt });
    }

    for (const [importPath, duplicates] of duplicateTracker.entries()) {
      for (const duplicate of duplicates.slice(1)) {
        diagnostics.add(
          createDiagnostic({
            code: "duplicate-import",
            target: duplicate,
            format: { importPath },
          }),
        );
      }
    }

    await loadImports(imports, basedir, getSourceFileLocationContext(file.file));
  }

  function getSourceFileLocationContext(sourcefile: SourceFile): LocationContext {
    const locationContext = sourceFileLocationContexts.get(sourcefile);
    compilerAssert(
      locationContext,
      `SourceFile ${sourcefile.path} should have a declaration locationContext.`,
      { file: sourcefile, pos: 0, end: 0 },
    );
    return locationContext;
  }

  async function loadImports(
    imports: Array<{ path: string; target: DiagnosticTarget | typeof NoTarget }>,
    relativeTo: string,
    locationContext: LocationContext,
  ) {
    // collect imports
    for (const { path, target } of imports) {
      await importPath(path, target, relativeTo, locationContext);
    }
  }

  async function importPath(
    path: string,
    target: DiagnosticTarget | typeof NoTarget,
    relativeTo: string,
    locationContext: LocationContext = { type: "project" },
  ) {
    if (isExternal(path)) {
      externals.push(path);
      return;
    }
    const library = await resolveTypeSpecLibrary(path, relativeTo, target);
    if (library === undefined) {
      return;
    }

    if (library.type === "module") {
      loadedLibraries.set(library.manifest.name, {
        path: library.path,
        manifest: library.manifest,
      });
      tracer?.trace(
        "import-resolution.library",
        `Loading library "${path}" from "${library.mainFile}"`,
      );

      const metadata = computeModuleMetadata(library);
      const features = await resolveLibraryFeatures(library.path);
      locationContext = {
        type: "library",
        metadata,
        ...(features && { features }),
      };
    }

    const importFilePath = library.type === "module" ? library.mainFile : library.path;
    const isDirectory = (await host.stat(importFilePath)).isDirectory();
    if (isDirectory) {
      await loadDirectory(importFilePath, locationContext, target);
      return;
    }

    return importFile(importFilePath, target, locationContext);
  }

  /**
   * resolves a module specifier like "myLib" to an absolute path where we can find the main of
   * that module, e.g. "/typespec/node_modules/myLib/main.tsp".
   */
  async function resolveTypeSpecLibrary(
    specifier: string,
    baseDir: string,
    target: DiagnosticTarget | typeof NoTarget,
  ): Promise<ModuleResolutionResult | undefined> {
    try {
      return await resolveModule(resolveModuleHost, specifier, {
        baseDir,
        directoryIndexFiles: ["main.tsp", "index.mjs", "index.js"],
        resolveMain(pkg) {
          // this lets us follow node resolve semantics more-or-less exactly
          // but using tspMain instead of main.
          return resolveTspMain(pkg) ?? pkg.main;
        },
        conditions: ["typespec"],
        fallbackOnMissingCondition: true,
      });
    } catch (e: any) {
      if (e instanceof ResolveModuleError) {
        diagnostics.add(moduleResolutionErrorToDiagnostic(e, specifier, target));
        return undefined;
      } else {
        throw e;
      }
    }
  }

  async function loadDirectory(
    dir: string,
    locationContext: LocationContext,
    diagnosticTarget: DiagnosticTarget | typeof NoTarget,
  ): Promise<string> {
    const mainFile = await resolveTypeSpecEntrypointForDir(host, dir, (x) => diagnostics.add(x));
    await loadTypeSpecFile(mainFile, locationContext, diagnosticTarget);
    return mainFile;
  }

  /**
   * Import the Javascript files decorator and lifecycle hooks.
   */
  async function importJsFile(
    path: string,
    locationContext: LocationContext,
    diagnosticTarget: DiagnosticTarget | typeof NoTarget,
  ) {
    const sourceFile = jsSourceFiles.get(path);
    if (sourceFile !== undefined) {
      return sourceFile;
    }

    const file = diagnostics.pipe(await loadJsFile(host, path, diagnosticTarget));
    if (file !== undefined) {
      sourceFileLocationContexts.set(file.file, locationContext);
      jsSourceFiles.set(path, file);
    }
    return file;
  }

  /**
   * Resolve the compiler features a library opted into via its own `tspconfig.yaml`.
   * Features are only honored when the library config is a project config (`kind: "project"`),
   * matching the rule that `features` is only meaningful in a project config.
   * @param libraryRoot Absolute path to the library root directory (containing `package.json`).
   */
  async function resolveLibraryFeatures(
    libraryRoot: string,
  ): Promise<readonly string[] | undefined> {
    if (libraryFeaturesCache.has(libraryRoot)) {
      return libraryFeaturesCache.get(libraryRoot);
    }
    // `lookup: false` restricts the search to the library root only, so we never pick up the
    // consuming project's config by walking up the directory tree.
    const config = await loadTypeSpecConfigForPath(host, libraryRoot, false, false);
    const features =
      config.diagnostics.length === 0 && config.kind === "project" ? config.features : undefined;
    libraryFeaturesCache.set(libraryRoot, features);
    return features;
  }
}

function computeModuleMetadata(module: ResolvedModule): ModuleLibraryMetadata {
  const metadata: ModuleLibraryMetadata = {
    type: "module",
    name: module.manifest.name,
  };

  if (module.manifest.homepage) {
    metadata.homepage = module.manifest.homepage;
  }
  if (module.manifest.bugs?.url) {
    metadata.bugs = { url: module.manifest.bugs?.url };
  }
  if (module.manifest.version) {
    metadata.version = module.manifest.version;
  }

  return metadata;
}

export async function loadJsFile(
  host: CompilerHost,
  path: string,
  diagnosticTarget: DiagnosticTarget | typeof NoTarget,
): Promise<[JsSourceFileNode | undefined, readonly Diagnostic[]]> {
  const file = createSourceFile("", path);
  const diagnostics: Diagnostic[] = [];
  const exports = await doIO(
    host.getJsImport,
    path,
    (x) => {
      diagnostics.push(
        createDiagnostic({
          code: "js-error",
          format: { specifier: path, error: x.message },
          target: diagnosticTarget,
        }),
      );
    },
    {
      diagnosticTarget,
      jsDiagnosticTarget: { file, pos: 0, end: 0 },
    },
  );

  if (!exports) {
    return [undefined, diagnostics];
  }

  const node: JsSourceFileNode = {
    kind: SyntaxKind.JsSourceFile,
    id: {
      kind: SyntaxKind.Identifier,
      sv: "",
      pos: 0,
      end: 0,
      symbol: undefined!,
      flags: NodeFlags.Synthetic,
    },
    esmExports: exports,
    file,
    namespaceSymbols: [],
    symbol: undefined!,
    pos: 0,
    end: 0,
    flags: NodeFlags.None,
    modifiers: [],
    modifierFlags: ModifierFlags.None,
  };
  return [node, diagnostics];
}

export function moduleResolutionErrorToDiagnostic(
  e: ResolveModuleError,
  specifier: string,
  sourceTarget: DiagnosticTarget | typeof NoTarget,
): Diagnostic {
  const target: DiagnosticTarget | typeof NoTarget = e.pkgJson
    ? {
        file: createSourceFile(e.pkgJson.file.text, e.pkgJson.file.path),
        pos: 0,
        end: 0,
      }
    : sourceTarget;
  switch (e.code) {
    case "MODULE_NOT_FOUND":
      return createDiagnostic({ code: "import-not-found", format: { path: specifier }, target });
    case "INVALID_MODULE":
    case "INVALID_MODULE_EXPORT_TARGET":
      return createDiagnostic({
        code: "library-invalid",
        format: { path: specifier, message: e.message },
        target,
      });
    case "INVALID_MAIN":
      return createDiagnostic({
        code: "library-invalid",
        format: { path: specifier, message: e.message },
        target,
      });
    default:
      return createDiagnostic({ code: "import-not-found", format: { path: specifier }, target });
  }
}

function memoize<T>(load: (path: string) => Promise<T>): (path: string) => Promise<T> {
  const cache = new Map<string, Promise<T>>();
  return (path) => {
    let result = cache.get(path);
    if (result === undefined) {
      result = load(path);
      cache.set(path, result);
    }
    return result;
  };
}
