import type { CompilerOptions, Program } from "@typespec/compiler";
import { getScopeViews, type ScopeView } from "@typespec/compiler/experimental";
import { createTestHost, expectDiagnosticEmpty } from "@typespec/compiler/testing";
import { VersioningTestLibrary } from "@typespec/versioning/testing";
import { expect, it } from "vitest";
import {
  findScopeDeclaration,
  getScopeAxes,
  getScopeDeclarations,
  getScopeMemberChanges,
  renderScopeType,
  selectScopeView,
} from "../src/scope-viewer-model.js";

async function compile(source: string) {
  const host = await createTestHost({ libraries: [VersioningTestLibrary] });
  host.addTypeSpecFile("main.tsp", source);
  const [, diagnostics] = await host.compileAndDiagnose("main.tsp", {
    noEmit: true,
    configFile: {
      kind: "project",
      projectRoot: ".",
      outputDir: "tsp-output",
      diagnostics: [],
      features: ["auto-decorators", "scoped-decorators"],
    },
  } as CompilerOptions);
  expectDiagnosticEmpty(diagnostics);
  return host.program;
}

function typeIn(view: ScopeView | Program, name: string) {
  const declarations =
    "selections" in view
      ? getScopeDeclarations(view.program, view.getGlobalNamespaceType())
      : getScopeDeclarations(view);
  return findScopeDeclaration(declarations, name);
}

it("renders scoped target names, docs, and tags while preserving canonical wire names", async () => {
  const program = await compile(`
    enum Clients {
      csharp,
      @Scopes.parent(Clients.csharp)
      provisioning,
      python,
    }
    @doc("Default doc")
    @doc("C# doc") when Clients.csharp
    @Scopes.name("CsharpWidget") when Clients.csharp
    @Scopes.name("ProvisioningWidget") when Clients.provisioning
    model Widget {
      @Scopes.name("UserId") when Clients.csharp
      user_id: string;
    }
  `);
  const views = getScopeViews(program);
  // Concrete parent `csharp` is selectable alongside `provisioning` and `python`.
  expect(getScopeAxes(views)[0].members.map((m) => m.name)).toEqual([
    "csharp",
    "provisioning",
    "python",
  ]);
  const csharp = selectScopeView(views, views[0], "Clients", "csharp")!;
  const provisioning = selectScopeView(views, csharp, "Clients", "provisioning")!;
  const baseWidget = typeIn(program, "Widget");
  const csWidget = typeIn(csharp, "Widget");
  const provWidget = typeIn(provisioning, "Widget");

  expect(renderScopeType(baseWidget, program)).toContain("model Widget");
  expect(renderScopeType(baseWidget, program)).toContain("user_id: string;");
  expect(renderScopeType(csWidget, csharp.program)).toContain("CsharpWidget /* wire: Widget */");
  expect(renderScopeType(provWidget, provisioning.program)).toContain(
    "ProvisioningWidget /* wire: Widget */",
  );
  expect(renderScopeType(provWidget, provisioning.program)).toContain(
    "UserId /* wire: user_id */: string;",
  );
  expect(
    getScopeMemberChanges(baseWidget, provWidget, program, provisioning.program),
  ).toMatchObject([{ name: "user_id", status: "changed" }]);
});

it("adjusts dependent version axes while preserving independent selections", async () => {
  const program = await compile(`
    import "@typespec/versioning";
    using Versioning;
    enum Clients { csharp, python }
    @versioned(Versions)
    namespace Library {
      enum Versions { l1, l2 }
      @doc("l2") when since(Library.Versions.l2)
      model Item {}
    }
    @versioned(Versions)
    namespace Service {
      enum Versions {
        @useDependency(Library.Versions.l1) v1,
        @useDependency(Library.Versions.l2) v2,
      }
      @doc("v2 csharp") when Clients.csharp & since(Service.Versions.v2)
      model Request { item: Library.Item; }
    }
  `);
  const views = getScopeViews(program);
  const python = views.find(
    (v) =>
      v.selections.some((s) => s.name === "python") && v.selections.some((s) => s.name === "v1"),
  )!;
  const selected = selectScopeView(views, python, "Library.Versions", "l2")!;
  expect(selected.selections.map((s) => s.name)).toEqual(
    expect.arrayContaining(["python", "v2", "l2"]),
  );
});
