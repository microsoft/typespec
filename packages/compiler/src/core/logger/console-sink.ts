import pc from "picocolors";
import type { Formatter } from "picocolors/types.js";
import { getRelatedLocations, getSourceLocation } from "../diagnostics.js";
import { getRelativePathFromDirectory } from "../path-utils.js";
import type {
  Diagnostic,
  LogLevel,
  LogSink,
  ProcessedLog,
  SourceLocation,
  TrackActionTask,
} from "../types.js";
import { DynamicTask } from "./dynamic-task.js";
import { getHighlightedLines, splitLines } from "./highlight.js";
import { supportsHyperlink } from "./support-hyperlinks.js";
/** @internal */
export interface FormatLogOptions {
  pathRelativeTo?: string;
  pretty?: boolean;
  excludeLogLevel?: boolean;
}
/** @internal */
export interface ConsoleSinkOptions extends FormatLogOptions {
  /** @internal */
  trackAction?: boolean;
}

/** @internal */
export function createConsoleSink(options: ConsoleSinkOptions = {}): LogSink {
  function log(data: ProcessedLog) {
    const isTTY = process.stdout?.isTTY && !process.env.CI;
    if (isTTY) {
      process.stdout.clearLine(0);
      process.stdout.cursorTo(0);
    }
    // eslint-disable-next-line no-console
    console.log(formatLog(data, options));
  }

  return {
    log,
    getPath: (path) =>
      options.pathRelativeTo
        ? getRelativePathFromDirectory(options.pathRelativeTo, path, false)
        : path,
    trackAction: options.trackAction
      ? (message, finalMessage, action) => trackAction(message, finalMessage, action)
      : undefined,
  };
}

const supportHyperLinks = supportsHyperlink(process.stdout);
function hyperlink(text: string, url: string | undefined, options: FormatLogOptions) {
  if (supportHyperLinks && url && options.pretty) {
    return `\u001B]8;;${url}\u0007${text}\u001B]8;;\u0007`;
  }
  return text;
}

/** @internal */
export function formatLog(log: ProcessedLog, options: FormatLogOptions): string {
  const code = log.code ? ` ${hyperlink(color(options, log.code, pc.gray), log.url, options)}` : "";
  const level: string = options.excludeLogLevel === true ? "" : formatLevel(options, log.level);
  const content = level || code ? `${level}${code}: ${log.message}` : log.message;
  const root = log.sourceLocation;
  if (root?.file) {
    const formattedLocation = formatSourceLocation(options, root);
    const sourcePreview = formatSourcePreview(options, root);
    const message = [`${formattedLocation} - ${content}${sourcePreview}`];

    for (const related of log.related ?? []) {
      const formattedLocation = formatSourceLocation(options, related.location);
      const sourcePreview = formatSourcePreview(options, related.location);
      message.push(indent(`${formattedLocation} - ${related.message}${sourcePreview}`));
    }

    return message.join("\n");
  } else {
    return content;
  }
}

/** Control console-style diagnostic presentation without writing to a log sink. */
export interface FormatDiagnosticOptions {
  /** Include colored severity/location text and a source preview; defaults to false. */
  readonly pretty?: boolean;
  /** Directory against which non-synthetic source paths should be displayed as relative paths. */
  readonly pathRelativeTo?: string;
}

/** Format a diagnostic, its source location, and template-instantiation context as a single string. */
export function formatDiagnostic(diagnostic: Diagnostic, options: FormatDiagnosticOptions = {}) {
  return formatLog(
    {
      code: diagnostic.code,
      level: diagnostic.severity,
      message: diagnostic.message,
      url: diagnostic.url,
      sourceLocation: getSourceLocation(diagnostic.target, { locateId: true }),
      related: getRelatedLocations(diagnostic),
    },
    { pretty: options?.pretty ?? false, pathRelativeTo: options?.pathRelativeTo },
  );
}

function color(options: FormatLogOptions, text: string, color: Formatter) {
  return options.pretty ? color(text) : text;
}

function formatLevel(options: FormatLogOptions, level: LogLevel) {
  switch (level) {
    case "error":
      return color(options, "error", pc.red);
    case "warning":
      return color(options, "warning", pc.yellow);
    case "trace":
      return color(options, "trace", pc.green);
  }
}

function formatSourceLocation(options: FormatLogOptions, location: SourceLocation) {
  const postition = getLineAndColumn(location);
  const prePath =
    options.pathRelativeTo && !location.isSynthetic
      ? getRelativePathFromDirectory(options.pathRelativeTo, location.file.path, false)
      : location.file.path;

  const path = color(options, prePath, pc.cyan);
  const line = color(options, postition.start.line.toString(), pc.yellow);
  const column = color(options, postition.start.column.toString(), pc.yellow);
  return `${path}:${line}:${column}`;
}

/**
 * Create a preview of where the log location is, underlining the target on every line it spans.
 *
 * ----------------------------------------------
 * > 6 | op doAlpha(@path id: string): abc;
 *     |                               ^^^
 */
function formatSourcePreview(options: FormatLogOptions, location: SourceLocation) {
  if (!options.pretty || location.isSynthetic) {
    return "";
  }
  const { start, end = start } = getLineAndColumn(location);
  const lines = splitLines(location.file.text);
  const displayLines = location.file.path.endsWith(".tsp")
    ? getHighlightedLines(location.file)
    : lines;
  const lineNumberWidth = end.line.toString().length;
  const markerGutter = pc.gray(`${" ".repeat(lineNumberWidth + 2)} |`);

  const result: string[] = [];
  for (let lineNumber = start.line; lineNumber <= end.line; lineNumber++) {
    const line = lines[lineNumber - 1] ?? "";
    const displayLine = displayLines[lineNumber - 1] ?? "";
    const markerStart = lineNumber === start.line ? start.column - 1 : 0;
    const markerEnd = lineNumber === end.line ? end.column - 1 : line.length;
    const gutter = pc.gray(` ${lineNumber.toString().padStart(lineNumberWidth)} |`);

    result.push(`${pc.red(pc.bold(">"))}${gutter}${line ? ` ${displayLine}` : ""}`);
    result.push(`${markerGutter} ${formatSourceMarker(line, markerStart, markerEnd)}`);
  }
  return `\n${result.join("\n")}`;
}

function formatSourceMarker(line: string, start: number, end: number): string {
  // Keep tabs so the marker stays aligned with tab-indented source.
  const spacing = line.slice(0, start).replace(/[^\t]/g, " ");
  const carets = "^".repeat(Math.max(end - start, 1));
  return spacing + pc.red(pc.bold(carets));
}

function indent(code: string) {
  return code
    .split("\n")
    .map((x) => `  ${x}`)
    .join("\n");
}

interface RealLocation {
  start: { line: number; column: number };
  end?: { line: number; column: number };
}

function getLineAndColumn(location: SourceLocation): RealLocation {
  const pos = location.file.getLineAndCharacterOfPosition(location.pos ?? 0);
  const end = location.end ? location.file.getLineAndCharacterOfPosition(location.end) : undefined;
  const result: RealLocation = {
    start: { line: pos.line + 1, column: pos.character + 1 },
  };
  if (end) {
    result.end = { line: end.line + 1, column: end.character + 1 };
  }
  return result;
}

async function trackAction<T>(
  message: string,
  finalMessage: string,
  asyncAction: (task: TrackActionTask) => Promise<T>,
): Promise<T> {
  const task = new DynamicTask(message, finalMessage, process.stderr);
  task.start();

  try {
    const result = await asyncAction(task);
    if (!task.isStopped) {
      task.succeed();
    }

    return result;
  } catch (error) {
    task.fail(message);
    throw error;
  }
}
