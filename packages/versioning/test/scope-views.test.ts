import {
  getAutoDecoratorValue,
  getDoc,
  getName,
  resolveEncodedName,
  type Program,
} from "@typespec/compiler";
import { createProgramView, getScopeViews, type ScopeView } from "@typespec/compiler/experimental";
import { expectDiagnosticEmpty, expectDiagnostics } from "@typespec/compiler/testing";
import { expect, it } from "vitest";
import { Tester } from "./test-host.js";

const compilerOptions = {
  noEmit: true,
  configFile: {
    projectRoot: ".",
    kind: "project" as const,
    features: ["auto-decorators", "scoped-decorators"],
    diagnostics: [],
    outputDir: "tsp-output",
  },
};

function findView(program: Program, ...names: string[]): ScopeView {
  const view = getScopeViews(program).find((candidate) =>
    names.every((name) => candidate.selections.some((selection) => selection.name === name)),
  );
  expect(view, `view with ${names.join(", ")}`).toBeDefined();
  return view!;
}

it("composes read-only version predicates and concrete parent scopes with versioning projections", async () => {
  const [{ program }, diagnostics] = await Tester.compileAndDiagnose(
    `
    @versioned(Versions)
    namespace Service;
    enum Versions { v1, v2 }
    enum Clients {
      csharp,
      @Scopes.parent(Clients.csharp)
      mgmt,
      @Scopes.parent(Clients.mgmt)
      provisioning,
      python,
    }
    auto dec clientName(target: unknown, name: valueof string);

    @Scopes.name("CsharpWidget") when Clients.csharp
    @Scopes.name("ProvisioningWidget") when Clients.provisioning & since(Versions.v2)
    @clientName("CsWidget") when Clients.csharp
    @clientName("ProvisioningWidget") when Clients.provisioning & since(Versions.v2)
    @doc("C# v1 doc") when Clients.csharp & before(Versions.v2)
    @doc("C# v2+ doc") when Clients.csharp & since(Versions.v2)
    model Widget {
      @renamedFrom(Versions.v2, "oldValue")
      @typeChangedFrom(Versions.v2, int32)
      @madeOptional(Versions.v2)
      @Scopes.name("CurrentValue") when Clients.csharp
      value?: string;
    }
  `,
    { compilerOptions },
  );
  expectDiagnosticEmpty(diagnostics);

  const widgetIn = (view: ScopeView) =>
    view.getGlobalNamespaceType().namespaces.get("Service")!.models.get("Widget")!;

  // Concrete parent `csharp` is selectable in both v1 and v2.
  const csV1 = findView(program, "v1", "csharp");
  expect(getName(csV1.program, widgetIn(csV1))).toBe("CsharpWidget");
  expect(getDoc(csV1.program, widgetIn(csV1))).toBe("C# v1 doc");
  // Versioning mutator still projects v1 shape (oldValue: int32, required) while scoped @Scopes.name resolves via Realm.sourceOf.
  const csV1Prop = widgetIn(csV1).properties.get("oldValue")!;
  expect(csV1Prop.type).toMatchObject({ name: "int32" });
  expect(csV1Prop.optional).toBe(false);
  expect(getName(csV1.program, csV1Prop)).toBe("CurrentValue");
  expect(resolveEncodedName(csV1.program, csV1Prop, "application/json")).toBe("oldValue");

  // Provisioning inherits C# in v1 and overrides in v2.
  const provV1 = findView(program, "v1", "provisioning");
  expect(getAutoDecoratorValue(provV1.program, "Service.clientName", widgetIn(provV1))).toEqual({
    name: "CsWidget",
  });
  expect(getName(provV1.program, widgetIn(provV1))).toBe("CsharpWidget");

  const provV2 = findView(program, "v2", "provisioning");
  expect(getAutoDecoratorValue(provV2.program, "Service.clientName", widgetIn(provV2))).toEqual({
    name: "ProvisioningWidget",
  });
  expect(getName(provV2.program, widgetIn(provV2))).toBe("ProvisioningWidget");
  expect(getDoc(provV2.program, widgetIn(provV2))).toBe("C# v2+ doc");
  const provV2Prop = widgetIn(provV2).properties.get("value")!;
  expect(provV2Prop.optional).toBe(true);
  expect(getName(provV2.program, provV2Prop)).toBe("CurrentValue");
  expect(resolveEncodedName(provV2.program, provV2Prop, "application/json")).toBe("value");

  // Python and default program see no C# scoped metadata.
  const pyV2 = findView(program, "v2", "python");
  expect(getAutoDecoratorValue(pyV2.program, "Service.clientName", widgetIn(pyV2))).toBeUndefined();
  const baseWidget = program
    .getGlobalNamespaceType()
    .namespaces.get("Service")!
    .models.get("Widget")!;
  expect(getName(program, baseWidget)).toBe("Widget");
  expect(getAutoDecoratorValue(program, "Service.clientName", baseWidget)).toBeUndefined();
});

it("implies dependency versions from the root service and keeps unrelated services separate", async () => {
  const [{ program }, diagnostics] = await Tester.compileAndDiagnose(
    `
    @versioned(Versions)
    namespace Library {
      enum Versions { l1, l2 }
      @doc("l2 item") when since(Library.Versions.l2)
      model Item {
        @added(Versions.l2) extra: string;
      }
    }
    @versioned(Versions)
    namespace Service {
      enum Versions {
        @useDependency(Library.Versions.l1) v1,
        @useDependency(Library.Versions.l2) v2,
      }
      @doc("v2 request") when since(Service.Versions.v2)
      model Request { item: Library.Item; }
    }
    @versioned(Versions)
    namespace Other {
      enum Versions { o1, o2 }
      @doc("o2 unrelated") when since(Other.Versions.o2)
      model Unrelated {
        @added(Versions.o2) extra: string;
      }
    }
  `,
    { compilerOptions },
  );
  expectDiagnosticEmpty(diagnostics);

  const views = getScopeViews(program);
  expect(views).toHaveLength(4);
  const libItem = program.getGlobalNamespaceType().namespaces.get("Library")!.models.get("Item")!;
  for (const view of views) {
    const names = view.selections.map((s) => s.name);
    expect(names.includes("l2")).toBe(names.includes("v2"));
    expect(getDoc(view.program, libItem)).toBe(names.includes("v2") ? "l2 item" : undefined);
  }

  // Direct createProgramView expands implied dependency version l2 automatically from v2.
  const v2Direct = createProgramView(program, ["Service.Versions.v2"]);
  expect(getDoc(v2Direct, libItem)).toBe("l2 item");
});

it("only offers the pinned version of a dependency used by an unversioned service", async () => {
  const [{ program }, diagnostics] = await Tester.compileAndDiagnose(
    `
    enum Clients { csharp, python }
    @versioned(Versions)
    namespace Library {
      enum Versions { l1, l2 }
      @doc("l1 csharp") when Clients.csharp & Library.Versions.l1
      model Item {
        @added(Versions.l2) extra: string;
      }
    }
    @useDependency(Library.Versions.l1)
    namespace Service {
      model Request { item: Library.Item; }
    }
  `,
    { compilerOptions },
  );
  expectDiagnosticEmpty(diagnostics);
  for (const view of getScopeViews(program)) {
    expect(view.selections.some((s) => s.name === "l2")).toBe(false);
  }
});

it("rejects versioning structural decorators with a when clause", async () => {
  const diagnostics = await Tester.diagnose(
    `
    @versioned(Versions)
    namespace Service;
    enum Versions { v1, v2 }
    enum Clients { csharp, python }
    model Widget {
      @added(Versions.v2) when Clients.csharp
      extra: string;
    }
  `,
    { compilerOptions },
  );
  expectDiagnostics(diagnostics, {
    code: "unscopable-decorator",
    message: /@TypeSpec\.Versioning\.added/,
  });
});
