import { stripVTControlCharacters } from "node:util";
import pc from "picocolors";
import { afterEach, expect, it, vi } from "vitest";
import type { Diagnostic } from "../../src/index.js";
import { createSourceFile, formatDiagnostic } from "../../src/index.js";

const colors = pc.createColors(true);

afterEach(() => vi.restoreAllMocks());

it.each([
  {
    path: "/main.tsp",
    source: "model Foo {}",
    highlighted: `${colors.cyan("model")} Foo {}`,
  },
  {
    path: "/tspconfig.yaml",
    source: 'emit: ["example"]',
    highlighted: 'emit: ["example"]',
  },
])("formats the source preview for $path only in pretty mode", ({ path, source, highlighted }) => {
  vi.spyOn(pc, "cyan").mockImplementation(colors.cyan);
  vi.spyOn(pc, "green").mockImplementation(colors.green);
  const diagnostic: Diagnostic = {
    code: "test.code",
    message: "This is a test diagnostic",
    severity: "error",
    target: { file: createSourceFile(source, path), pos: 0, end: source.length },
  };

  const [, preview] = formatDiagnostic(diagnostic, { pretty: true }).split("\n");
  expect(preview).toBe(`${pc.red(pc.bold(">"))}${pc.gray(" 1 |")} ${highlighted}`);
  expect(formatDiagnostic(diagnostic, { pretty: false })).toBe(
    `${path}:1:1 - error test.code: This is a test diagnostic`,
  );
});

it("handles synthetic sources", async () => {
  const diagnostic: Diagnostic = {
    code: "test.code",
    message: "This is a test diagnostic",
    severity: "warning",
    target: {
      file: createSourceFile("", "<unknown location>"),
      pos: 0,
      end: 0,
      isSynthetic: true,
    },
  };

  const formatted = formatDiagnostic(diagnostic, { pathRelativeTo: "/" });
  expect(formatted).toBe("<unknown location>:1:1 - warning test.code: This is a test diagnostic");
});

function formatPretty(
  pos: number,
  end: number,
  source = "model Foo {\n  bar: UnknownType;\n}\n",
): string {
  const diagnostic: Diagnostic = {
    code: "test.code",
    message: "This is a test diagnostic",
    severity: "error",
    target: {
      file: createSourceFile(source, "/main.tsp"),
      pos,
      end,
    },
  };
  return stripVTControlCharacters(
    formatDiagnostic(diagnostic, { pretty: true, pathRelativeTo: "/" }),
  );
}

it("underlines the target in the source preview", () => {
  expect(formatPretty(19, 30)).toBe(
    [
      "main.tsp:2:8 - error test.code: This is a test diagnostic",
      "> 2 |   bar: UnknownType;",
      "    |        ^^^^^^^^^^^",
    ].join("\n"),
  );
});

it("underlines every line of a multi-line target in the source preview", () => {
  expect(formatPretty(0, 33)).toBe(
    [
      "main.tsp:1:1 - error test.code: This is a test diagnostic",
      "> 1 | model Foo {",
      "    | ^^^^^^^^^^^",
      "> 2 |   bar: UnknownType;",
      "    | ^^^^^^^^^^^^^^^^^^^",
      "> 3 | }",
      "    | ^",
    ].join("\n"),
  );
});

it.each(["\r\n", "\r"])("previews the reported line with %j line endings", (eol) => {
  const source = `model Foo {${eol}  bar: UnknownType;${eol}}${eol}`;
  const pos = source.indexOf("UnknownType");
  expect(formatPretty(pos, pos + "UnknownType".length, source)).toBe(
    [
      "main.tsp:2:8 - error test.code: This is a test diagnostic",
      "> 2 |   bar: UnknownType;",
      "    |        ^^^^^^^^^^^",
    ].join("\n"),
  );
});

it("keeps Unicode line separators within the reported line", () => {
  const source = "model Foo {\u2028bar: UnknownType; }";
  const pos = source.indexOf("UnknownType");
  expect(formatPretty(pos, pos + "UnknownType".length, source)).toBe(
    [
      "main.tsp:1:18 - error test.code: This is a test diagnostic",
      "> 1 | model Foo {\u2028bar: UnknownType; }",
      "    |                  ^^^^^^^^^^^",
    ].join("\n"),
  );
});

it("aligns line numbers when the target crosses a digit boundary", () => {
  const source = `${"\n".repeat(8)}model Foo {\n}`;
  expect(formatPretty(8, source.length, source)).toBe(
    [
      "main.tsp:9:1 - error test.code: This is a test diagnostic",
      ">  9 | model Foo {",
      "     | ^^^^^^^^^^^",
      "> 10 | }",
      "     | ^",
    ].join("\n"),
  );
});
