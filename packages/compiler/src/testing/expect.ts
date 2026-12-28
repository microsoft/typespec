import { fail, match, strictEqual } from "assert";
import { getSourceLocation } from "../core/diagnostics.js";
import { formatDiagnostic } from "../core/logger/console-sink.js";
import { NoTarget, type Diagnostic } from "../core/types.js";
import { isArray } from "../utils/misc.js";
import { resolveVirtualPath } from "./test-utils.js";

/**
 * Assert that the collection contains neither warnings nor errors.
 * @param diagnostics Diagnostics
 */
export function expectDiagnosticEmpty(diagnostics: readonly Diagnostic[]) {
  if (diagnostics.length > 0) {
    fail(`Unexpected diagnostics:\n${formatDiagnostics(diagnostics)}`);
  }
}

function formatDiagnostics(diagnostics: readonly Diagnostic[]) {
  return diagnostics.map((x) => formatDiagnostic(x)).join("\n");
}
/**
 * Partial expectations for one diagnostic. Omitted fields are not checked.
 */
export interface DiagnosticMatch {
  /**
   * Exact diagnostic code, including the library prefix for library diagnostics.
   */
  code?: string;

  /**
   * Exact message text, or a regular expression tested against the message.
   */
  message?: string | RegExp;

  /**
   * Required severity; omitted to accept either warnings or errors.
   */
  severity?: "error" | "warning";

  /**
   * Source path, resolved against the virtual test root for strings, or matched as a full path by a regular expression.
   */
  file?: string | RegExp;

  /**
   * Zero-based UTF-16 start offset in the diagnostic's full source file, including generated test prefixes.
   */
  pos?: number;

  /**
   * Exclusive UTF-16 end offset in the diagnostic's full source file.
   */
  end?: number;
}

/**
 * Options for {@link expectDiagnostics}.
 */
export interface ExpectDiagnosticsOptions {
  /**
   * When true, the number of diagnostics must equal the number of expectations.
   * @default true
   */
  strict?: boolean;

  /**
   * When true, diagnostics must appear in the same order as the expectations.
   * When false, expectations can match diagnostics in any order.
   * @default true
   */
  fixedOrder?: boolean;
}

/**
 * Match diagnostics by index (or in any order when `fixedOrder: false`), checking only the specified fields of each expectation.
 * Strict mode is enabled by default and also requires equal array lengths. With `strict: false`,
 * extra diagnostics are allowed.
 * File or offset expectations require the diagnostic to have a source target.
 *
 * @param diagnostics Diagnostics in reporting order.
 * @param match A single expectation or an array of expectations.
 * @param options Controls strict length checking and ordering.
 */
export function expectDiagnostics(
  diagnostics: readonly Diagnostic[],
  match: DiagnosticMatch | DiagnosticMatch[],
  options: ExpectDiagnosticsOptions = {},
) {
  const { strict = true, fixedOrder = true } = options;
  const array = isArray(match) ? match : [match];

  if (strict && array.length !== diagnostics.length) {
    fail(
      `Expected ${array.length} diagnostics but found ${diagnostics.length}:\n ${formatDiagnostics(
        diagnostics,
      )}`,
    );
  }

  if (!fixedOrder) {
    if (array.length > diagnostics.length) {
      fail(
        `Expected at least ${array.length} diagnostics but found ${diagnostics.length}:\n ${formatDiagnostics(
          diagnostics,
        )}`,
      );
    }

    // Bipartite matching: each expectation must match a distinct diagnostic.
    const diagToExp = new Array<number>(diagnostics.length).fill(-1);
    function tryMatch(expIndex: number, visited: boolean[]): boolean {
      const expectation = array[expIndex];
      for (let diagIndex = 0; diagIndex < diagnostics.length; diagIndex++) {
        if (visited[diagIndex]) continue;
        if (diagnosticMatches(diagnostics[diagIndex], expectation)) {
          visited[diagIndex] = true;
          if (diagToExp[diagIndex] === -1 || tryMatch(diagToExp[diagIndex], visited)) {
            diagToExp[diagIndex] = expIndex;
            return true;
          }
        }
      }
      return false;
    }

    // Later expectations can still claim diagnostics that would otherwise
    // be reported as mismatches for the first failed expectation.
    let firstUnmatched: number | undefined;
    for (let i = 0; i < array.length; i++) {
      if (!tryMatch(i, new Array<boolean>(diagnostics.length).fill(false))) {
        firstUnmatched ??= i;
      }
    }
    if (firstUnmatched !== undefined) {
      const i = firstUnmatched;
      const expectation = array[i];
      const candidate =
        diagnostics.find(
          (diagnostic, index) =>
            diagToExp[index] === -1 &&
            (expectation.code === undefined || diagnostic.code === expectation.code) &&
            !diagnosticMatches(diagnostic, expectation),
        ) ??
        diagnostics.find(
          (diagnostic) =>
            diagnostic.code === expectation.code && !diagnosticMatches(diagnostic, expectation),
        );
      if (candidate !== undefined) {
        assertDiagnosticMatch(candidate, expectation, i, diagnostics, false);
      }
      const expected = JSON.stringify(expectation, (_key, value) =>
        value instanceof RegExp ? value.toString() : value,
      );
      const sep = "-".repeat(100);
      fail(
        `Expected diagnostic at index ${i} (${expected}) was not found.\nDiagnostics found:\n${sep}\n${formatDiagnostics(diagnostics)}\n${sep}`,
      );
    }
    return;
  }

  for (let i = 0; i < array.length; i++) {
    assertDiagnosticMatch(diagnostics[i], array[i], i, diagnostics);
  }
}

function assertDiagnosticMatch(
  diagnostic: Diagnostic,
  expectation: DiagnosticMatch,
  i: number,
  diagnostics: readonly Diagnostic[],
  fixedOrder = true,
) {
  const sep = "-".repeat(100);
  const message = `Diagnostics found:\n${sep}\n${formatDiagnostics(diagnostics)}\n${sep}`;
  if (expectation.code !== undefined) {
    strictEqual(
      diagnostic.code,
      expectation.code,
      `Diagnostic at index ${i} has non matching code.\n${message}`,
    );
  }

  if (expectation.message !== undefined) {
    matchStrOrRegex(
      diagnostic.message,
      fixedOrder ? expectation.message : freshPattern(expectation.message),
      `Diagnostic at index ${i} has non matching message.\nExpected: ${expectation.message}\nActual: ${diagnostic.message}\n${message}`,
    );
  }
  if (expectation.severity !== undefined) {
    strictEqual(
      diagnostic.severity,
      expectation.severity,
      `Diagnostic at index ${i} has non matching severity.\n${message}`,
    );
  }
  if (
    expectation.file !== undefined ||
    expectation.pos !== undefined ||
    expectation.end !== undefined
  ) {
    if (diagnostic.target === NoTarget) {
      fail(`Diagnostics at index ${i} expected to have a target.\n${message}`);
    }
    const source = getSourceLocation(diagnostic.target);

    if (expectation.file !== undefined) {
      matchStrOrRegex(
        source.file.path,
        typeof expectation.file === "string"
          ? resolveVirtualPath(expectation.file)
          : fixedOrder
            ? expectation.file
            : freshPattern(expectation.file),
        `Diagnostics at index ${i} has non matching file.\n${message}`,
      );
    }

    if (expectation.pos !== undefined) {
      strictEqual(
        source.pos,
        expectation.pos,
        `Diagnostic at index ${i} has non-matching start position.`,
      );
    }

    if (expectation.end !== undefined) {
      strictEqual(
        source.end,
        expectation.end,
        `Diagnostic at index ${i} has non-matching end position.`,
      );
    }
  }
}

function diagnosticMatches(diagnostic: Diagnostic, expectation: DiagnosticMatch): boolean {
  if (expectation.code !== undefined && diagnostic.code !== expectation.code) {
    return false;
  }
  if (
    expectation.message !== undefined &&
    !strOrRegexMatches(diagnostic.message, expectation.message)
  ) {
    return false;
  }
  if (expectation.severity !== undefined && diagnostic.severity !== expectation.severity) {
    return false;
  }
  if (
    expectation.file !== undefined ||
    expectation.pos !== undefined ||
    expectation.end !== undefined
  ) {
    if (diagnostic.target === NoTarget) {
      return false;
    }
    const source = getSourceLocation(diagnostic.target);
    if (
      expectation.file !== undefined &&
      !strOrRegexMatches(
        source.file.path,
        typeof expectation.file === "string"
          ? resolveVirtualPath(expectation.file)
          : expectation.file,
      )
    ) {
      return false;
    }
    if (expectation.pos !== undefined && source.pos !== expectation.pos) {
      return false;
    }
    if (expectation.end !== undefined && source.end !== expectation.end) {
      return false;
    }
  }
  return true;
}

function freshPattern<T extends string | RegExp>(value: T): T | RegExp {
  return value instanceof RegExp && (value.global || value.sticky) ? new RegExp(value) : value;
}

function strOrRegexMatches(value: string, expectation: string | RegExp): boolean {
  if (typeof expectation === "string") return value === expectation;
  return freshPattern(expectation).test(value);
}

function matchStrOrRegex(value: string, expectation: string | RegExp, assertMessage: string) {
  if (typeof expectation === "string") {
    strictEqual(value, expectation, assertMessage);
  } else {
    match(value, expectation, assertMessage);
  }
}
