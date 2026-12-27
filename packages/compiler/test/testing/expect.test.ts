import { describe, expect, it } from "vitest";
import { createSourceFile } from "../../src/core/source-file.js";
import { NoTarget, type Diagnostic } from "../../src/core/types.js";
import { expectDiagnostics } from "../../src/testing/expect.js";

function makeDiagnostic(code: string, message = `Message for ${code}`): Diagnostic {
  return {
    code,
    severity: "error",
    message,
    target: NoTarget,
  };
}

describe("compiler: testing: expectDiagnostics", () => {
  it("reserves matching diagnostics before reporting an unordered mismatch", () => {
    const one = makeDiagnostic("a", "one");
    const wrong = makeDiagnostic("a", "wrong");
    for (const diagnostics of [
      [one, wrong],
      [wrong, one],
    ]) {
      expect(() =>
        expectDiagnostics(
          diagnostics,
          [
            { code: "a", message: "two" },
            { code: "a", message: "one" },
          ],
          { fixedOrder: false },
        ),
      ).toThrow(/Expected: two\s+Actual: wrong/);
    }
  });

  it("respects a sticky regex's starting position in ordered mode", () => {
    const pattern = /x/y;
    pattern.lastIndex = 1;
    expectDiagnostics([makeDiagnostic("a", "ax")], { message: pattern });
  });

  it("reports a same-code mismatch even if a broader expectation matched it", () => {
    const a = makeDiagnostic("a", "actual");
    const b = makeDiagnostic("b", "other");
    for (const diagnostics of [
      [a, b],
      [b, a],
    ]) {
      expect(() =>
        expectDiagnostics(diagnostics, [{}, { code: "a", message: "expected" }], {
          fixedOrder: false,
        }),
      ).toThrow(/Expected: expected\s+Actual: actual/);
    }
  });

  it("does not reuse one diagnostic for two unordered expectations", () => {
    expect(() =>
      expectDiagnostics(
        [makeDiagnostic("a", "first"), makeDiagnostic("a", "second")],
        [
          { code: "a", message: "first" },
          { code: "a", message: "first" },
        ],
        { fixedOrder: false },
      ),
    ).toThrow(/non matching message/);
  });

  it("preserves regex state while reassigning unordered matches", () => {
    const pattern = /x/g;
    pattern.lastIndex = 1;
    expectDiagnostics(
      [makeDiagnostic("a", "x"), makeDiagnostic("b", "x")],
      [{ message: pattern }, { code: "a" }],
      { fixedOrder: false },
    );
    expect(pattern.lastIndex).toBe(1);
  });

  it("shows the expected regex and actual message for a same-code mismatch", () => {
    expect(() =>
      expectDiagnostics(
        [makeDiagnostic("a", "actual")],
        { code: "a", message: /expected/i },
        { fixedOrder: false },
      ),
    ).toThrow(/\/expected\/i[\s\S]*actual/);
  });

  it("checks severity and real source locations in unordered matches", () => {
    const diagnostic: Diagnostic = {
      ...makeDiagnostic("a"),
      target: { file: createSourceFile("abc", "/example.tsp"), pos: 1, end: 2 },
    };
    const options = { fixedOrder: false };
    expectDiagnostics(
      [makeDiagnostic("b"), diagnostic],
      [{ file: /example\.tsp$/, pos: 1, end: 2, severity: "error" }, { code: "b" }],
      options,
    );
    expect(() => expectDiagnostics([diagnostic], { pos: 0 }, options)).toThrow(/start position/);
    expect(() => expectDiagnostics([diagnostic], { severity: "warning" }, options)).toThrow(
      /severity/,
    );
    expect(() => expectDiagnostics([makeDiagnostic("b")], { pos: 1 }, options)).toThrow(
      /have a target/,
    );
  });

  it("matches diagnostics in order by default", () => {
    const diagnostics = [makeDiagnostic("a"), makeDiagnostic("b")];
    expectDiagnostics(diagnostics, [{ code: "a" }, { code: "b" }]);
  });

  it("fails when diagnostics are out of order by default", () => {
    const diagnostics = [makeDiagnostic("a"), makeDiagnostic("b")];
    let failed = false;
    try {
      expectDiagnostics(diagnostics, [{ code: "b" }, { code: "a" }]);
    } catch {
      failed = true;
    }
    if (!failed) {
      throw new Error("Expected expectDiagnostics to fail when order does not match");
    }
  });

  it("matches diagnostics in any order when fixedOrder is false", () => {
    const diagnostics = [makeDiagnostic("a"), makeDiagnostic("b")];
    expectDiagnostics(diagnostics, [{ code: "b" }, { code: "a" }], {
      fixedOrder: false,
    });
  });

  it("handles overlapping expectations when fixedOrder is false", () => {
    const diagnostics = [makeDiagnostic("a", "first"), makeDiagnostic("a", "second")];
    expectDiagnostics(diagnostics, [{ code: "a" }, { code: "a", message: "first" }], {
      fixedOrder: false,
    });
  });

  it("allows extra diagnostics when strict is false and fixedOrder is false", () => {
    const diagnostics = [makeDiagnostic("a"), makeDiagnostic("b"), makeDiagnostic("c")];
    expectDiagnostics(diagnostics, [{ code: "c" }, { code: "a" }], {
      strict: false,
      fixedOrder: false,
    });
  });

  it("fails when strict is true and counts differ even with fixedOrder: false", () => {
    const diagnostics = [makeDiagnostic("a"), makeDiagnostic("b")];
    let failed = false;
    try {
      expectDiagnostics(diagnostics, [{ code: "b" }], { fixedOrder: false });
    } catch {
      failed = true;
    }
    if (!failed) {
      throw new Error("Expected expectDiagnostics to fail when strict is true and counts differ");
    }
  });

  it("fails when an expectation is not matched with fixedOrder: false", () => {
    const diagnostics = [makeDiagnostic("a"), makeDiagnostic("b")];
    let failed = false;
    try {
      expectDiagnostics(diagnostics, [{ code: "b" }, { code: "c" }], {
        fixedOrder: false,
      });
    } catch {
      failed = true;
    }
    if (!failed) {
      throw new Error("Expected expectDiagnostics to fail when an expectation is missing");
    }
  });
});
