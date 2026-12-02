import { describe, expect, it } from "vitest";
import { getAutoDecoratorValue } from "../../src/core/auto-decorator.js";
import type { CompilerOptions } from "../../src/core/options.js";
import type { Program } from "../../src/core/program.js";
import {
  createProgramView,
  getScopedDecoratorEntries,
  getScopeViews,
  registerScopeViewAxis,
} from "../../src/experimental/index.js";
import {
  getAllTags,
  getDoc,
  getName,
  getSummary,
  getTags,
  resolveEncodedName,
} from "../../src/lib/decorators.js";
import {
  createTestHost,
  expectDiagnosticEmpty,
  expectDiagnostics,
} from "../../src/testing/index.js";
import { $ } from "../../src/typekit/index.js";

function options(features = ["auto-decorators", "scoped-decorators"]): CompilerOptions {
  return {
    noEmit: true,
    configFile: { projectRoot: ".", kind: "project", features, diagnostics: [], outputDir: "out" },
  };
}

async function compile(code: string, features?: string[]) {
  const host = await createTestHost();
  host.addTypeSpecFile("main.tsp", code);
  await host.compileAndDiagnose("main.tsp", options(features));
  return host.program;
}

function view(program: Program, name: string) {
  const result = getScopeViews(program).find((x) => x.name === name);
  expect(result, `view ${name}`).toBeDefined();
  return result!;
}

function model(program: Program, name: string) {
  return program.getGlobalNamespaceType().models.get(name)!;
}

const clients = `enum Clients { csharp, python, java }`;

describe("canonical graph & hidden-by-default metadata", () => {
  it("never mutates type.name or leaks scoped metadata into the default program", async () => {
    const program = await compile(`
      ${clients}
      auto dec clientName(target: unknown, name: valueof string);

      @Scopes.name("CsharpWidget") when Clients.csharp
      @clientName("CsWidget") when Clients.csharp
      @doc("C# widget") when Clients.csharp
      model Widget {
        @Scopes.name("UserId") when Clients.csharp
        user_id: string;
      }
    `);
    expectDiagnosticEmpty(program.diagnostics);

    const widget = model(program, "Widget");
    const prop = widget.properties.get("user_id")!;

    // Default program sees canonical names and no conditioned metadata.
    expect(widget.name).toBe("Widget");
    expect(prop.name).toBe("user_id");
    expect(getName(program, widget)).toBe("Widget");
    expect(getName(program, prop)).toBe("user_id");
    expect(getDoc(program, widget)).toBeUndefined();
    expect(getAutoDecoratorValue(program, "clientName", widget)).toBeUndefined();

    // Scoped ProgramView resolves @Scopes.name, @doc, and auto dec while preserving canonical Type.name and wire name.
    const csharpView = view(program, "Clients.csharp").program;
    expect(csharpView.getGlobalNamespaceType()).toBe(program.getGlobalNamespaceType());
    expect(widget.name).toBe("Widget");
    expect(prop.name).toBe("user_id");
    expect(getName(csharpView, widget)).toBe("CsharpWidget");
    expect(getName(csharpView, prop)).toBe("UserId");
    expect($(csharpView).type.getName(prop)).toBe("UserId");
    expect(resolveEncodedName(csharpView, prop, "application/json")).toBe("user_id");
    expect(getDoc(csharpView, widget)).toBe("C# widget");
    expect($(csharpView).type.getDoc(widget)).toBe("C# widget");
    expect(getAutoDecoratorValue(csharpView, "clientName", widget)).toEqual({ name: "CsWidget" });

    // Python view gets defaults, not C# values.
    const pythonView = view(program, "Clients.python").program;
    expect(getName(pythonView, widget)).toBe("Widget");
    expect(getAutoDecoratorValue(pythonView, "clientName", widget)).toBeUndefined();
  });

  it("interns ProgramView per selection and exposes scoped entries for introspection", async () => {
    const program = await compile(`
      ${clients}
      auto dec clientName(target: unknown, name: valueof string);
      @clientName("CsWidget") when Clients.csharp
      @clientName("PyWidget") when Clients.python
      model Widget {}
    `);
    expectDiagnosticEmpty(program.diagnostics);
    const widget = model(program, "Widget");

    const v1 = createProgramView(program, ["Clients.csharp"]);
    const v2 = createProgramView(program, ["Clients.csharp"]);
    expect(v1).toBe(v2);
    expect(createProgramView(program, [])).toBe(program);

    const entries = getScopedDecoratorEntries(program, "clientName", widget);
    expect(entries).toHaveLength(2);
    expect(entries.map((e) => e.value)).toEqual([{ name: "PyWidget" }, { name: "CsWidget" }]);
  });
});

describe("hierarchy & merge semantics", () => {
  it("keeps parent scopes concrete and resolves override specificity across hierarchies and augments", async () => {
    const program = await compile(`
      enum Clients {
        csharp,
        @Scopes.parent(Clients.csharp)
        mgmt,
        @Scopes.parent(Clients.mgmt)
        provisioning,
        python,
      }
      @@doc(Widget, "provisioning") when Clients.provisioning;
      @doc("csharp") when Clients.csharp
      @doc("mgmt") when Clients.mgmt
      @doc("default")
      @summary("csharp summary") when Clients.csharp
      model Widget {}
    `);
    expectDiagnosticEmpty(program.diagnostics);

    // Every scope member, including parents csharp and mgmt, is a concrete view.
    expect(getScopeViews(program).map((x) => x.name)).toEqual([
      "Clients.csharp",
      "Clients.mgmt",
      "Clients.provisioning",
      "Clients.python",
    ]);

    const widget = model(program, "Widget");
    expect(getDoc(program, widget)).toBe("default");
    expect(getDoc(view(program, "Clients.python").program, widget)).toBe("default");
    expect(getDoc(view(program, "Clients.csharp").program, widget)).toBe("csharp");
    expect(getDoc(view(program, "Clients.mgmt").program, widget)).toBe("mgmt");
    expect(getDoc(view(program, "Clients.provisioning").program, widget)).toBe("provisioning");
    expect(getSummary(view(program, "Clients.provisioning").program, widget)).toBe(
      "csharp summary",
    );
  });

  it("accumulates repeatable @tag decorators instead of erasing unscoped tags", async () => {
    const program = await compile(`
      enum Clients {
        csharp,
        @Scopes.parent(Clients.csharp)
        provisioning,
        python,
      }
      @tag("common")
      @tag("csharp-a") when Clients.csharp
      @tag("csharp-b") when Clients.csharp
      @tag("provisioning") when Clients.provisioning
      op ping(): void;
    `);
    expectDiagnosticEmpty(program.diagnostics);

    const ping = program.getGlobalNamespaceType().operations.get("ping")!;
    expect(getTags(program, ping)).toEqual(["common"]);
    expect(getTags(view(program, "Clients.python").program, ping)).toEqual(["common"]);
    expect(getTags(view(program, "Clients.csharp").program, ping)).toEqual([
      "common",
      "csharp-b",
      "csharp-a",
    ]);
    expect(getAllTags(view(program, "Clients.provisioning").program, ping)).toEqual(
      expect.arrayContaining(["common", "csharp-a", "csharp-b", "provisioning"]),
    );
  });

  it("reports incomparable overlapping override applications", async () => {
    const program = await compile(`
      ${clients}
      enum Targets { client, server }
      @doc("a") when Clients.csharp
      @doc("b") when Targets.client
      model Widget {}
    `);
    expectDiagnostics(program.diagnostics, {
      code: "ambiguous-scoped-value",
      message: /in scope view: Clients\.csharp \+ Targets\.client/,
    });
  });

  it("allows an explicit intersection to resolve an overlap", async () => {
    const program = await compile(`
      ${clients}
      enum Targets { client, server }
      @doc("a") when Clients.csharp
      @doc("b") when Targets.client
      @doc("both") when Clients.csharp & Targets.client
      model Widget {}
    `);
    expectDiagnosticEmpty(program.diagnostics);
    const widget = model(program, "Widget");
    expect(getDoc(view(program, "Clients.csharp + Targets.client").program, widget)).toBe("both");
  });
});

describe("validation", () => {
  it("rejects unopted extern decorators with a when clause", async () => {
    const program = await compile(`
      ${clients}
      model Widget {
        @encodedName("application/json", "userId") when Clients.csharp
        user_id: string;
      }
    `);
    expectDiagnostics(program.diagnostics, {
      code: "unscopable-decorator",
      message: /@TypeSpec\.encodedName/,
    });
  });

  it("validates decorator arguments and target types unconditionally", async () => {
    const program = await compile(`
      using TypeSpec.Reflection;
      ${clients}
      auto dec label(target: Model, value: valueof string);
      @label(123) when Clients.python
      model Widget {}
    `);
    expectDiagnostics(program.diagnostics, { code: "invalid-argument" });
  });

  it("rejects since/before on unordered enums", async () => {
    const program = await compile(`
      enum Versions { v1, v2 }
      @doc("v2+") when since(Versions.v2)
      model Widget {}
    `);
    expectDiagnostics(program.diagnostics, {
      code: "invalid-scope-condition",
      message: /ordered \(versioning\) axis/,
    });
  });

  it("rejects visibility classes as scope axes", async () => {
    const program = await compile(`
      model Widget {
        @doc("read") when Lifecycle.Read
        id: string;
      }
    `);
    expectDiagnostics(program.diagnostics, {
      code: "invalid-scope-condition",
      message: /visibility class/,
    });
  });

  it("warns about conditions no view satisfies", async () => {
    const program = await compile(`
      ${clients}
      @doc("never") when Clients.csharp & Clients.python
      model Widget {}
    `);
    expectDiagnostics(program.diagnostics, { code: "unreachable-scope-condition" });
  });

  it("fails closed when reachable scope combinations exceed the validation budget", async () => {
    // 5 axes * 6 members each = 7776 > 4096
    const axes = ["A", "B", "C", "D", "E"]
      .map((name) => `enum ${name} { m1, m2, m3, m4, m5, m6 }`)
      .join("\n");
    const program = await compile(`
      ${axes}
      @doc("too many") when A.m1 & B.m1 & C.m1 & D.m1 & E.m1
      model Widget {}
    `);
    expectDiagnostics(program.diagnostics, {
      code: "scope-validation-limit-exceeded",
    });
  });

  it("requires the scoped-decorators feature", async () => {
    const program = await compile(`${clients} @doc("x") when Clients.csharp model Widget {}`, []);
    expectDiagnostics(program.diagnostics, { code: "scoped-decorator-disabled" });
  });

  it("keeps 'when' usable as an identifier", async () => {
    const program = await compile(`
      enum Kind { when, other }
      model Event { @doc("x") when: utcDateTime; }
    `);
    expectDiagnosticEmpty(program.diagnostics);
    expect(model(program, "Event").properties.has("when")).toBe(true);
  });

  it("orders since/before ranges syntactically on registered ordered axes", async () => {
    const host = await createTestHost();
    host.addTypeSpecFile(
      "main.tsp",
      `
      enum Releases { r1, r2, r3 }
      @doc("r1+") when since(Releases.r1)
      @doc("r2+") when since(Releases.r2)
      model Widget {}
      `,
    );
    await host.compileAndDiagnose("main.tsp", options());
    // Without axis registration, since() reports range error.
    expectDiagnostics(host.program.diagnostics, [
      { code: "invalid-scope-condition", message: /ordered/ },
      { code: "invalid-scope-condition", message: /ordered/ },
    ]);
    // Registering an ordered axis allows direct ProgramView resolution.
    const releases = host.program.getGlobalNamespaceType().enums.get("Releases")!;
    registerScopeViewAxis(host.program, { enum: releases, ordered: true });
    const widget = model(host.program, "Widget");
    expect(getDoc(createProgramView(host.program, [releases.members.get("r1")!]), widget)).toBe(
      "r1+",
    );
    expect(getDoc(createProgramView(host.program, [releases.members.get("r2")!]), widget)).toBe(
      "r2+",
    );
    expect(getDoc(createProgramView(host.program, [releases.members.get("r3")!]), widget)).toBe(
      "r2+",
    );
  });
});
