import { describe, it } from "vitest";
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
    expectDiagnostics(diagnostics, [{ code: "b" }, { code: "a" }], { fixedOrder: false });
  });

  it("handles overlapping expectations when fixedOrder is false", () => {
    const diagnostics = [makeDiagnostic("a", "first"), makeDiagnostic("a", "second")];
    expectDiagnostics(
      diagnostics,
      [{ code: "a" }, { code: "a", message: "first" }],
      { fixedOrder: false },
    );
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
      expectDiagnostics(diagnostics, [{ code: "b" }, { code: "c" }], { fixedOrder: false });
    } catch {
      failed = true;
    }
    if (!failed) {
      throw new Error("Expected expectDiagnostics to fail when an expectation is missing");
    }
  });
});
