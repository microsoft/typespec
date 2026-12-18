import type { Diagnostic, Model, ModelProperty, Program, Type, TypeKind } from "@typespec/compiler";
import { getMediaTypeHint } from "@typespec/compiler";
import {
  type unsafe_MutatorWithNamespace as MutatorWithNamespace,
  unsafe_mutateSubgraphWithNamespace,
} from "@typespec/compiler/experimental";
import type { TesterInstance } from "@typespec/compiler/testing";
import { expectDiagnosticEmpty, expectDiagnostics } from "@typespec/compiler/testing";
import { $ } from "@typespec/compiler/typekit";
import { deepStrictEqual, ok } from "assert";
import { beforeEach, describe, expect, it } from "vitest";
import {
  getMergePatchProperties,
  getMergePatchPropertySource,
  getMergePatchSource,
  isMergePatch,
} from "../src/experimental/merge-patch/helpers.js";
import { isMergePatchBody } from "../src/experimental/merge-patch/internal.js";
import { getAllHttpServices, getHttpService } from "../src/operations.js";
import type { HttpOperation, RouteResolutionOptions } from "../src/types.js";
import { diagnoseOperations, getOperationsWithServiceNamespace, Tester } from "./test-host.js";

let runner: TesterInstance;
beforeEach(async () => {
  runner = await Tester.createInstance();
});

const cloneNamespaceMutator: MutatorWithNamespace = {
  name: "CloneNamespaceForMergePatchRegression",
  Namespace: { mutate: () => {} },
  Interface: { mutate: () => {} },
  Operation: { mutate: () => {} },
  Model: { mutate: () => {} },
  ModelProperty: { mutate: () => {} },
  Union: { mutate: () => {} },
  UnionVariant: { mutate: () => {} },
};

function checkNullableUnion(program: Program, union: Type): boolean {
  return (
    $(program).union.is(union) &&
    union.variants.size === 2 &&
    [...union.variants.values()].some(
      (v) => $(program).intrinsic.is(v.type) && v.type.name === $(program).intrinsic.null.name,
    )
  );
}

function getNonNullableType(union: Type): Type | undefined {
  const program: Program = runner.program;
  if (!$(program).union.is(union)) return undefined;
  const values = [...union.variants.values()]
    .filter((v) => v.type !== $(program).intrinsic.null)
    .flatMap((variant) => variant.type);
  if (values.length !== 1) return undefined;
  return values[0];
}

function checkProperty(
  model: Model,
  name: string,
  optional: boolean,
  kind: TypeKind,
  typeName?: string,
): ModelProperty {
  const prop = model.properties.get(name);
  ok(prop);
  expect(prop.optional).toBe(optional);
  deepStrictEqual(prop.type.kind, kind);
  if (typeName && (prop.type.kind === "Model" || prop.type.kind === "Scalar")) {
    expect(prop.type.name).toStrictEqual(typeName);
  }
  return prop;
}

function isNullableUnion(property: ModelProperty) {
  const program: Program = runner.program;
  deepStrictEqual(property.type.kind, "Union");
  expect(checkNullableUnion(program, property.type)).toBe(true);
  return property;
}
async function compileAndDiagnoseWithRunner(
  runner: TesterInstance,
  code: string,
  options?: RouteResolutionOptions,
): Promise<[HttpOperation[], readonly Diagnostic[]]> {
  await runner.compileAndDiagnose(
    `@service(#{title: "Test Service"}) namespace TestService;
      ${code}`,
  );
  const [services] = getAllHttpServices(runner.program, options);
  return [services[0].operations, runner.program.diagnostics];
}

async function compileAndCloneServiceWithRunner(
  runner: TesterInstance,
  code: string,
  options?: RouteResolutionOptions,
): Promise<[HttpOperation[], readonly Diagnostic[]]> {
  await runner.compileAndDiagnose(
    `@service(#{title: "Test Service"}) namespace TestService;
      ${code}`,
  );

  const [services, httpDiagnostics] = getAllHttpServices(runner.program, options);
  const clonedSubgraph = unsafe_mutateSubgraphWithNamespace(
    runner.program,
    [cloneNamespaceMutator],
    services[0].namespace,
  );

  if (clonedSubgraph.type.kind !== "Namespace") {
    throw new Error("Expected namespace clone when mutating service");
  }

  const [clonedService, clonedDiagnostics] = getHttpService(
    runner.program,
    clonedSubgraph.type,
    options,
  );

  return [
    clonedService.operations,
    [...runner.program.diagnostics, ...httpDiagnostics, ...clonedDiagnostics],
  ];
}

describe("metadata tests", () => {
  async function testMetadata(
    prop: string,
    metadataType: string,
    propValue: string = "string",
  ): Promise<void> {
    const diag = await diagnoseOperations(`
      model Foo {
        ${metadataType} ${prop}: ${propValue};
        name: string;
        description?: string;
      }
      @patch op update(@body body: MergePatchUpdate<Foo>): void;`);
    expectDiagnostics(diag, {
      code: "@typespec/http/merge-patch-contains-metadata",
      message: `The MergePatch transform does not operate on http envelope metadata.  Remove any http metadata decorators ('@query', '@header', '@path', '@cookie', '@statusCode') from the model passed to the MergePatch template. Found '${metadataType}' decorating property '${prop}'`,
    });
  }
  it("emits a diagnostic when mergePatch target contains @path metadata", async () => {
    await testMetadata("id", "@path");
  });
  it("emits a diagnostic when mergePatch target contains @query metadata", async () => {
    await testMetadata("id", "@query");
  });
  it("emits a diagnostic when mergePatch target contains @header metadata", async () => {
    await testMetadata("id", "@header");
  });
  it("emits a diagnostic when mergePatch target contains @cookie metadata", async () => {
    await testMetadata("id", "@cookie");
  });
  it("emits a disgnostic when mergePatch target contains @statusCode metadata", async () => {
    await testMetadata("code", "@statusCode", "200");
  });
});
describe("http operation support", () => {
  it("uses the merge-patch content type for explicit body", async () => {
    const [program, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@body body: MergePatchUpdate<Foo>): void;`);
    expectDiagnosticEmpty(diag);
    expect(program[0].parameters?.body?.contentTypes).toBeDefined();
    expect(program[0].parameters?.body?.contentTypes).toEqual(["application/merge-patch+json"]);
  });
  it("uses the merge-patch content type for explicit bodyRoot", async () => {
    const [program, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@bodyRoot body: MergePatchUpdate<Foo>): void;`);
    expectDiagnosticEmpty(diag);
    expect(program[0].parameters?.body?.contentTypes).toBeDefined();
    expect(program[0].parameters?.body?.contentTypes).toEqual(["application/merge-patch+json"]);
  });
  it("uses the merge-patch content type for implicit body", async () => {
    const [program, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(body: MergePatchUpdate<Foo>): void;`);
    expectDiagnosticEmpty(diag);
    expect(program[0].parameters?.body?.contentTypes).toBeDefined();
    expect(program[0].parameters?.body?.contentTypes).toEqual(["application/merge-patch+json"]);
  });
  it("uses the merge-patch content type for spread", async () => {
    const [program, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(...MergePatchUpdate<Foo>): void;`);
    expectDiagnosticEmpty(diag);
    expect(program[0].parameters?.body?.contentTypes).toBeDefined();
    expect(program[0].parameters?.body?.contentTypes).toEqual(["application/merge-patch+json"]);
  });
  it("emits a diagnostic if content-type is specified with merge-patch @body", async () => {
    const [_, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
        
      @patch op update(@header("Content-type") contentType: "application/json", @body body: MergePatchUpdate<Foo>): void;`);
    expectDiagnostics(diag, {
      code: "@typespec/http/merge-patch-content-type",
      message:
        "The content-type of a request using a merge-patch template should be 'application/merge-patch+json' detected a header with content-type 'application/json'.",
    });
  });
  it("emits a diagnostic if content-type is specified with merge-patch union @body", async () => {
    const [_, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@header("Content-type") contentType: "application/json", @body body: MergePatchUpdate<Foo> | null): void;`);
    expectDiagnostics(diag, {
      code: "@typespec/http/merge-patch-content-type",
      message:
        "The content-type of a request using a merge-patch template should be 'application/merge-patch+json' detected a header with content-type 'application/json'.",
    });
  });
  it("emits a diagnostic if content-type is specified with merge-patch @bodyRoot", async () => {
    const [_, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@header("Content-type") contentType: "application/json", @bodyRoot body: MergePatchUpdate<Foo>): void;`);
    expectDiagnostics(diag, {
      code: "@typespec/http/merge-patch-content-type",
      message:
        "The content-type of a request using a merge-patch template should be 'application/merge-patch+json' detected a header with content-type 'application/json'.",
    });
  });
  it("emits a diagnostic if content-type is specified with implicit body", async () => {
    const [_, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@header("Content-type") contentType: "application/json", body: MergePatchUpdate<Foo>): void;`);
    expectDiagnostics(diag, {
      code: "@typespec/http/merge-patch-content-type",
      message:
        "The content-type of a request using a merge-patch template should be 'application/merge-patch+json' detected a header with content-type 'application/json'.",
    });
  });

  it("emits a diagnostic if content-type is specified with spread", async () => {
    const [_, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@header("Content-type") contentType: "application/json", ...MergePatchUpdate<Foo>): void;`);
    expectDiagnostics(diag, {
      code: "@typespec/http/merge-patch-content-type",
      message:
        "The content-type of a request using a merge-patch template should be 'application/merge-patch+json' detected a header with content-type 'application/json'.",
    });
  });

  it("allows setting a compatible content-type with MergePatch", async () => {
    const [_, diag] = await getOperationsWithServiceNamespace(`
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@header("Content-type") contentType: "application/merge-patch+json", ...MergePatchUpdate<Foo>): void;`);
    expectDiagnosticEmpty(diag);
  });
});
describe("mutator validation", () => {
  it("sets media type hint on transformed models", async () => {
    const [program, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Child {
        id: string;
      }

      model Foo {
        id: string;
        child?: Child;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): void;`,
    );

    expectDiagnosticEmpty(diag);
    const bodyType = program[0].parameters?.body?.type;
    ok(bodyType);
    deepStrictEqual(bodyType.kind, "Model");
    expect(getMediaTypeHint(runner.program, bodyType)).toBe("application/merge-patch+json");

    const childProp = bodyType.properties.get("child");
    ok(childProp);
    const childType = getNonNullableType(childProp.type);
    ok(childType);
    deepStrictEqual(childType.kind, "Model");
    expect(getMediaTypeHint(runner.program, childType)).toBe("application/merge-patch+json");
  });

  it("preserves merge-patch metadata for template spread bodies after namespace mutation", async () => {
    const [operations, diag] = await compileAndCloneServiceWithRunner(
      runner,
      `
      model Foo {
        id: string;
        name: string;
        description?: string;
      }

      op Wrapper<Parameters extends TypeSpec.Reflection.Model>(...Parameters): void;

      @patch op update is Wrapper<MergePatchUpdate<Foo>>;
      `,
    );

    expectDiagnosticEmpty(diag);

    const body = operations[0].parameters?.body;
    ok(body);
    expect(body.contentTypes).toEqual(["application/merge-patch+json"]);
    expect(isMergePatchBody(runner.program, body.type)).toBe(true);

    deepStrictEqual(body.type.kind, "Model");
    const description = body.type.properties.get("description");
    ok(description);
    expect(getMergePatchPropertySource(runner.program, description)).toBeDefined();
  });

  it("handles optional and required properties", async () => {
    const [program, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@body body: MergePatchUpdate<Foo>): void;`,
    );
    expectDiagnosticEmpty(diag);
    const bodyType = program[0].parameters?.body?.type;
    ok(bodyType);
    deepStrictEqual(bodyType.kind, "Model");
    expect(bodyType.properties.get("id")?.optional).toBe(true);
    expect(bodyType.properties.get("name")?.optional).toBe(true);
    const description = bodyType.properties.get("description");
    ok(description);
    expect(description.optional).toBe(true);
    expect(checkNullableUnion(runner.program, description!.type)).toBe(true);
  });

  function validateResource(model: Model): void {
    checkProperty(model, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(model, "name", true, "Union"));
    isNullableUnion(checkProperty(model, "quantity", true, "Union"));
    expect(
      isNullableUnion(checkProperty(model, "color", true, "Union")).defaultValue,
    ).toBeUndefined();
    expect(
      isNullableUnion(checkProperty(model, "flavor", true, "Union")).defaultValue,
    ).toBeUndefined();
    expect(checkProperty(model, "related", true, "Union").defaultValue).toBeUndefined();
  }
  it("correctly transforms complex type properties", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model SubResource {
        name: string;
        description?: string;
      }

      model Resource {
       id: string;
       name?: string;
       quantity?: safeint;
       color: "blue" | "green" | "red" = "blue";
       flavor?: "vanilla" | "chocolate" | "strawberry" = "vanilla";
       related?: Record<Resource>;
       children?: SubResource[];
       tags?: string[];
     }
      @patch op update(@body body: MergePatchUpdate<Resource>): Resource;`,
    );
    expectDiagnosticEmpty(diag);
    const bodyType = typeGraph[0].parameters?.body?.type;
    ok(bodyType);
    deepStrictEqual(bodyType.kind, "Model");
    validateResource(bodyType);
    const related = checkProperty(bodyType, "related", true, "Union");
    ok(related);
    expect(checkNullableUnion(runner.program, related.type)).toBe(true);
    const resource = getNonNullableType(related.type);
    ok(resource);
    deepStrictEqual(resource.kind, "Model");
    const recordValue = $(runner.program).record.getElementType(resource);
    ok(recordValue);
    expect(checkNullableUnion(runner.program, recordValue)).toBe(true);
    const valueResource = getNonNullableType(recordValue);
    ok(valueResource);
    deepStrictEqual(valueResource.kind, "Model");
    validateResource(valueResource);
    const array = checkProperty(bodyType, "children", true, "Union");
    ok(array);
    deepStrictEqual(array.type.kind, "Union");
    const realArray = getNonNullableType(array.type);
    ok(realArray);
    deepStrictEqual(realArray.kind, "Model");
    expect($(runner.program).array.is(realArray)).toBe(true);
    const arraySchema = $(runner.program).array.getElementType(realArray);
    ok(arraySchema);
    deepStrictEqual(arraySchema.kind, "Model");
    checkProperty(arraySchema, "name", false, "Scalar", "string");
    checkProperty(arraySchema, "description", true, "Scalar", "string");
  });
  it("handles inherited discriminators", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      @discriminator("kind")
      model BaseResource {
        kind: string;
        name: string;
        description?: string;
      }

      model Resource extends BaseResource {
       kind: "Resource";
       id: string;
       quantity?: safeint;
     }
      @patch op update(@body body: MergePatchUpdate<BaseResource>): BaseResource;`,
    );
    expectDiagnosticEmpty(diag);
    const bodyType = typeGraph[0].parameters?.body?.type;
    ok(bodyType);
    deepStrictEqual(bodyType.kind, "Model");
    checkProperty(bodyType, "kind", false, "Scalar", "string");
    checkProperty(bodyType, "name", true, "Scalar", "string");
    isNullableUnion(checkProperty(bodyType, "description", true, "Union"));
  });

  it("handles union discriminators", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      enum WidgetKind {
        Heavy,
        Light,
      }

      model HeavyWidget {
        kind: WidgetKind.Heavy;
        id: string;
        weight: int32 = 10;
        color: "red" | "blue";
      }

      model LightWidget {
        kind: WidgetKind.Light;
        id: string;
        weight: int32 = 10;
        color: "red" | "blue";
      }

      @discriminated
      union Widget {
        heavy: HeavyWidget,
        light: LightWidget,
      }
      
      model Entity {
        widget: Widget;
      }

      @patch op update(@body body: MergePatchUpdate<Entity>): Entity;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const bodyType = checkProperty(envelope, "widget", true, "Union").type;
    deepStrictEqual(bodyType.kind, "Union");
    deepStrictEqual(bodyType.variants.size, 2);
    for (const [_, variant] of bodyType.variants) {
      deepStrictEqual(variant.type.kind, "Model");
      checkProperty(variant.type, "kind", false, "EnumMember");
      checkProperty(variant.type, "id", true, "Scalar", "string");
      isNullableUnion(checkProperty(variant.type, "weight", true, "Union"));
      checkProperty(variant.type, "color", true, "Union");
    }
  });
});
describe("emitter apis", () => {
  it("recognizes mergePatch models and properties", async () => {
    const [program, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Foo {
        id: string;
        name: string;
        description?: string;
      }
      @patch op update(@body body: MergePatchUpdate<Foo>): void;`,
    );
    expectDiagnosticEmpty(diag);
    const bodyType = program[0].parameters?.body?.type;
    ok(bodyType);
    deepStrictEqual(bodyType.kind, "Model");
    expect(isMergePatch(runner.program, bodyType)).toBe(true);
    const sourceModel = getMergePatchSource(runner.program, bodyType);
    ok(sourceModel);
    deepStrictEqual(sourceModel.kind, "Model");
    expect(sourceModel.name).toStrictEqual("Foo");
    const nameProp = bodyType.properties.get("name");
    ok(nameProp);
    let mpProps = getMergePatchProperties(runner.program, nameProp);
    ok(mpProps);
    expect(mpProps.erasable).toBe(false);
    expect(mpProps.updateBehavior).toStrictEqual("replace");
    deepStrictEqual(mpProps.sourceProperty, sourceModel.properties.get("name"));
    const idProp = bodyType.properties.get("id");
    ok(idProp);
    mpProps = getMergePatchProperties(runner.program, idProp);
    ok(mpProps);
    expect(mpProps.erasable).toBe(false);
    expect(mpProps.updateBehavior).toStrictEqual("replace");
    deepStrictEqual(mpProps.sourceProperty, sourceModel.properties.get("id"));
    const descriptionProp = bodyType.properties.get("description");
    ok(descriptionProp);
    mpProps = getMergePatchProperties(runner.program, descriptionProp);
    ok(mpProps);
    expect(mpProps.erasable).toBe(true);
    expect(mpProps.updateBehavior).toStrictEqual("replace");
    deepStrictEqual(mpProps.sourceProperty, sourceModel.properties.get("description"));
  });
});
describe("visibility transforms", () => {
  it("allows invisible metadata in MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Foo {
        @visibility(Lifecycle.Create, Lifecycle.Read)
        @path id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    isNullableUnion(checkProperty(envelope, "description", true, "Union"));
    isNullableUnion(checkProperty(envelope, "updateOnly", true, "Union"));
    expect(envelope.properties.size).toBe(2);
  });
  it("handles basic visibility for MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Foo {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    checkProperty(envelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(envelope, "description", true, "Union"));
    isNullableUnion(checkProperty(envelope, "updateOnly", true, "Union"));
    expect(envelope.properties.size).toBe(3);
  });
  it("handles complex array property visibility for MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Bar[];
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const array = checkProperty(envelope, "subject", true, "Model").type;
    deepStrictEqual(array.kind, "Model");
    const innerEnvelope = array.indexer?.value;
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", false, "Scalar", "string");
    checkProperty(innerEnvelope, "description", true, "Scalar", "string");
    checkProperty(innerEnvelope, "createOnly", true, "Scalar", "string");
    expect(innerEnvelope.properties.size).toBe(3);
  });
  it("handles model is with MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Bar[];
      }
      
      model Baz is MergePatchUpdate<Foo>;

      @patch op update(@body body: Baz): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const array = checkProperty(envelope, "subject", true, "Model").type;
    deepStrictEqual(array.kind, "Model");
    const innerEnvelope = array.indexer?.value;
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", false, "Scalar", "string");
    checkProperty(innerEnvelope, "description", true, "Scalar", "string");
    checkProperty(innerEnvelope, "createOnly", true, "Scalar", "string");
    expect(innerEnvelope.properties.size).toBe(3);
  });
  it("handles complex record property visibility for MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Record<Bar>;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const record = checkProperty(envelope, "subject", true, "Model").type;
    deepStrictEqual(record.kind, "Model");
    const value = record.indexer?.value;
    ok(value);
    expect(checkNullableUnion(runner.program, value)).toBe(true);
    const innerEnvelope = getNonNullableType(value);
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "createOnly", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
    expect(innerEnvelope.properties.size).toBe(4);
  });
  it("handles complex (required) model property visibility for MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Bar;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const innerEnvelope = checkProperty(envelope, "subject", true, "Model").type;
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
    expect(innerEnvelope.properties.size).toBe(3);
  });
  it("handles complex tuple model property visibility for MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: [Bar];
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const tuple = checkProperty(envelope, "subject", true, "Tuple").type;
    ok(tuple);
    deepStrictEqual(tuple.kind, "Tuple");
    const innerEnvelope = tuple.values[0];
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", false, "Scalar", "string");
    checkProperty(innerEnvelope, "description", true, "Scalar", "string");
    checkProperty(innerEnvelope, "createOnly", true, "Scalar", "string");
    expect(innerEnvelope.properties.size).toBe(3);
  });
  it("handles complex (optional) model property visibility for MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject?: Bar;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const union = isNullableUnion(checkProperty(envelope, "subject", true, "Union")).type;
    ok(union);
    deepStrictEqual(union.kind, "Union");
    const innerEnvelope = getNonNullableType(union);
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "createOnly", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
    expect(innerEnvelope.properties.size).toBe(4);
  });
  it("handles complex union property visibility for MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }

      model Baz {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Bar | Baz;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const union = checkProperty(envelope, "subject", true, "Union").type;
    ok(union);
    deepStrictEqual(union.kind, "Union");
    for (const [_, variant] of union.variants) {
      const innerEnvelope = variant.type;
      ok(innerEnvelope);
      deepStrictEqual(innerEnvelope.kind, "Model");
      checkProperty(innerEnvelope, "id", true, "Scalar", "string");
      isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
      isNullableUnion(checkProperty(innerEnvelope, "createOnly", true, "Union"));
      isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
      expect(innerEnvelope.properties.size).toBe(4);
    }
  });
  it("handles basic visibility for MergePatchCreateOrUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Foo {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }

      @patch op update(@body body: MergePatchCreateOrUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    checkProperty(envelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(envelope, "description", true, "Union"));
    isNullableUnion(checkProperty(envelope, "createOnly", true, "Union"));
    isNullableUnion(checkProperty(envelope, "updateOnly", true, "Union"));
    expect(envelope.properties.size).toBe(4);
  });
  it("handles complex array property visibility for MergePatchCreateOrUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Bar[];
      }

      @patch op update(@body body: MergePatchCreateOrUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const array = checkProperty(envelope, "subject", true, "Model").type;
    deepStrictEqual(array.kind, "Model");
    const innerEnvelope = array.indexer?.value;
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", false, "Scalar", "string");
    checkProperty(innerEnvelope, "description", true, "Scalar", "string");
    checkProperty(innerEnvelope, "createOnly", true, "Scalar", "string");
    expect(innerEnvelope.properties.size).toBe(3);
  });
  it("handles complex record property visibility for MergePatchCreateOrUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Record<Bar>;
      }

      @patch op update(@body body: MergePatchCreateOrUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const record = checkProperty(envelope, "subject", true, "Model").type;
    deepStrictEqual(record.kind, "Model");
    const value = record.indexer?.value;
    ok(value);
    expect(checkNullableUnion(runner.program, value)).toBe(true);
    const innerEnvelope = getNonNullableType(value);
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "createOnly", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
    expect(innerEnvelope.properties.size).toBe(4);
  });
  it("handles complex (required) model property visibility for MergePatchCreateOrUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Bar;
      }

      @patch op update(@body body: MergePatchCreateOrUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const innerEnvelope = checkProperty(envelope, "subject", true, "Model").type;
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "createOnly", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
    expect(innerEnvelope.properties.size).toBe(4);
  });
  it("handles complex (optional) model property visibility for MergePatchCreateOrUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject?: Bar;
      }

      @patch op update(@body body: MergePatchCreateOrUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const union = isNullableUnion(checkProperty(envelope, "subject", true, "Union")).type;
    ok(union);
    deepStrictEqual(union.kind, "Union");
    const innerEnvelope = getNonNullableType(union);
    ok(innerEnvelope);
    deepStrictEqual(innerEnvelope.kind, "Model");
    checkProperty(innerEnvelope, "id", true, "Scalar", "string");
    isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "createOnly", true, "Union"));
    isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
    expect(innerEnvelope.properties.size).toBe(4);
  });
  it("handles complex union property visibility for MergePatchCreateOrUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Bar {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }

      model Baz {
        id: string;
        description?: string;
        @visibility(Lifecycle.Create)
        createOnly?: string;
        @visibility(Lifecycle.Update)
        updateOnly?: string;
        @visibility(Lifecycle.Read)
        readOnly?: string;
      }
      
      model Foo {
        subject: Bar | Baz;
      }

      @patch op update(@body body: MergePatchCreateOrUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");
    const union = checkProperty(envelope, "subject", true, "Union").type;
    ok(union);
    deepStrictEqual(union.kind, "Union");
    for (const [_, variant] of union.variants) {
      const innerEnvelope = variant.type;
      ok(innerEnvelope);
      deepStrictEqual(innerEnvelope.kind, "Model");
      checkProperty(innerEnvelope, "id", true, "Scalar", "string");
      isNullableUnion(checkProperty(innerEnvelope, "description", true, "Union"));
      isNullableUnion(checkProperty(innerEnvelope, "createOnly", true, "Union"));
      isNullableUnion(checkProperty(innerEnvelope, "updateOnly", true, "Union"));
      expect(innerEnvelope.properties.size).toBe(4);
    }
  });

  it("allows null record values to delete individual keys in MergePatchUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Widget {
        name: string;
      }
      model Foo {
        tags?: Record<string>;
        values?: Record<string | int32>;
        nullableValues?: Record<string | null>;
        widgets?: Record<Widget>;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");

    // tags: Record<string> -> value is string | null
    const tagsRecord = getNonNullableType(checkProperty(envelope, "tags", true, "Union").type);
    ok(tagsRecord);
    deepStrictEqual(tagsRecord.kind, "Model");
    const tagsValue = tagsRecord.indexer?.value;
    ok(tagsValue);
    expect(checkNullableUnion(runner.program, tagsValue)).toBe(true);
    const tagsScalar = getNonNullableType(tagsValue);
    ok(tagsScalar);
    deepStrictEqual(tagsScalar.kind, "Scalar");
    expect(tagsScalar.name).toBe("string");

    // values: Record<string | int32> -> value is (string | int32) | null
    const valuesRecord = getNonNullableType(checkProperty(envelope, "values", true, "Union").type);
    ok(valuesRecord);
    deepStrictEqual(valuesRecord.kind, "Model");
    const valuesVal = valuesRecord.indexer?.value;
    ok(valuesVal);
    expect(checkNullableUnion(runner.program, valuesVal)).toBe(true);
    const nonNullValues = getNonNullableType(valuesVal);
    ok(nonNullValues);
    deepStrictEqual(nonNullValues.kind, "Union");
    expect(nonNullValues.variants.size).toBe(2);

    // nullableValues: Record<string | null> -> value is already nullable (string | null), no extra null
    const nullableRecord = getNonNullableType(
      checkProperty(envelope, "nullableValues", true, "Union").type,
    );
    ok(nullableRecord);
    deepStrictEqual(nullableRecord.kind, "Model");
    const nullableVal = nullableRecord.indexer?.value;
    ok(nullableVal);
    expect(checkNullableUnion(runner.program, nullableVal)).toBe(true);
    const nonNullPart = getNonNullableType(nullableVal);
    ok(nonNullPart);
    deepStrictEqual(nonNullPart.kind, "Scalar");
    expect(nonNullPart.name).toBe("string");

    // widgets: Record<Widget> -> value is WidgetMergePatchUpdateOrCreate | null
    const widgetsRecord = getNonNullableType(
      checkProperty(envelope, "widgets", true, "Union").type,
    );
    ok(widgetsRecord);
    deepStrictEqual(widgetsRecord.kind, "Model");
    const widgetsVal = widgetsRecord.indexer?.value;
    ok(widgetsVal);
    expect(checkNullableUnion(runner.program, widgetsVal)).toBe(true);
    const widgetModel = getNonNullableType(widgetsVal);
    ok(widgetModel);
    deepStrictEqual(widgetModel.kind, "Model");
    expect(widgetModel.name).toBe("WidgetMergePatchUpdateOrCreate");
  });

  it("allows null record values to delete individual keys in MergePatchCreateOrUpdate", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model Widget {
        name: string;
      }
      model Foo {
        tags?: Record<string>;
        values?: Record<string | int32>;
        nullableValues?: Record<string | null>;
        widgets?: Record<Widget>;
      }

      @patch op update(@body body: MergePatchCreateOrUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");

    // tags: Record<string> -> value is string | null
    const tagsRecord = getNonNullableType(checkProperty(envelope, "tags", true, "Union").type);
    ok(tagsRecord);
    deepStrictEqual(tagsRecord.kind, "Model");
    const tagsValue = tagsRecord.indexer?.value;
    ok(tagsValue);
    expect(checkNullableUnion(runner.program, tagsValue)).toBe(true);
    const tagsScalar = getNonNullableType(tagsValue);
    ok(tagsScalar);
    deepStrictEqual(tagsScalar.kind, "Scalar");
    expect(tagsScalar.name).toBe("string");

    // values: Record<string | int32> -> value is (string | int32) | null
    const valuesRecord = getNonNullableType(checkProperty(envelope, "values", true, "Union").type);
    ok(valuesRecord);
    deepStrictEqual(valuesRecord.kind, "Model");
    const valuesVal = valuesRecord.indexer?.value;
    ok(valuesVal);
    expect(checkNullableUnion(runner.program, valuesVal)).toBe(true);
    const nonNullValues = getNonNullableType(valuesVal);
    ok(nonNullValues);
    deepStrictEqual(nonNullValues.kind, "Union");
    expect(nonNullValues.variants.size).toBe(2);

    // nullableValues: Record<string | null> -> value is already nullable (string | null), no extra null
    const nullableRecord = getNonNullableType(
      checkProperty(envelope, "nullableValues", true, "Union").type,
    );
    ok(nullableRecord);
    deepStrictEqual(nullableRecord.kind, "Model");
    const nullableVal = nullableRecord.indexer?.value;
    ok(nullableVal);
    expect(checkNullableUnion(runner.program, nullableVal)).toBe(true);
    const nonNullPart = getNonNullableType(nullableVal);
    ok(nonNullPart);
    deepStrictEqual(nonNullPart.kind, "Scalar");
    expect(nonNullPart.name).toBe("string");

    // widgets: Record<Widget> -> value is WidgetMergePatchCreateOrUpdate | null
    const widgetsRecord = getNonNullableType(
      checkProperty(envelope, "widgets", true, "Union").type,
    );
    ok(widgetsRecord);
    deepStrictEqual(widgetsRecord.kind, "Model");
    const widgetsVal = widgetsRecord.indexer?.value;
    ok(widgetsVal);
    expect(checkNullableUnion(runner.program, widgetsVal)).toBe(true);
    const widgetModel = getNonNullableType(widgetsVal);
    ok(widgetModel);
    deepStrictEqual(widgetModel.kind, "Model");
    expect(widgetModel.name).toBe("WidgetMergePatchCreateOrUpdate");
  });

  it("preserves Record<never>, handles mixed property/record models, replace-only arrays/tuples, object-enveloped discriminated unions, and recursive unions", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model MixedTags {
        label: string;
        ...Record<string>;
      }
      @discriminated
      union EnvelopedEvent {
        empty: null,
        text: string,
      }
      union Loop {
        self: Loop,
        text: string,
      }
      model Foo {
        sealed?: Record<never>;
        mixed?: MixedTags;
        arrayRecords?: Record<string>[];
        tupleRecords?: [Record<string>];
        event?: EnvelopedEvent;
        loop?: Loop;
        loopRecord?: Record<Loop>;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");

    // sealed: Record<never> -> indexer remains never
    const sealed = getNonNullableType(checkProperty(envelope, "sealed", true, "Union").type);
    ok(sealed);
    deepStrictEqual(sealed.kind, "Model");
    deepStrictEqual(sealed.indexer?.value.kind, "Intrinsic");
    expect(sealed.indexer?.value.name).toBe("never");

    // mixed: MixedTags -> string indexer becomes string | null
    const mixed = getNonNullableType(checkProperty(envelope, "mixed", true, "Union").type);
    ok(mixed);
    deepStrictEqual(mixed.kind, "Model");
    ok(mixed.indexer?.value);
    expect(checkNullableUnion(runner.program, mixed.indexer.value)).toBe(true);

    // arrayRecords: Record<string>[] -> replace-only keeps indexer as string
    const arrayRecords = getNonNullableType(
      checkProperty(envelope, "arrayRecords", true, "Union").type,
    );
    ok(arrayRecords);
    deepStrictEqual(arrayRecords.kind, "Model");
    const arrayElement = arrayRecords.indexer?.value;
    ok(arrayElement);
    deepStrictEqual(arrayElement.kind, "Model");
    deepStrictEqual(arrayElement.indexer?.value.kind, "Scalar");
    expect(arrayElement.indexer?.value.name).toBe("string");

    // tupleRecords: [Record<string>] -> replace-only keeps indexer as string
    const tupleRecords = getNonNullableType(
      checkProperty(envelope, "tupleRecords", true, "Union").type,
    );
    ok(tupleRecords);
    deepStrictEqual(tupleRecords.kind, "Tuple");
    const tupleElement = tupleRecords.values[0];
    ok(tupleElement);
    deepStrictEqual(tupleElement.kind, "Model");
    deepStrictEqual(tupleElement.indexer?.value.kind, "Scalar");
    expect(tupleElement.indexer?.value.name).toBe("string");

    // event: object-enveloped @discriminated union with null variant is still wrapped with | null
    const eventUnion = checkProperty(envelope, "event", true, "Union").type;
    expect(checkNullableUnion(runner.program, eventUnion)).toBe(true);

    // loop / loopRecord: recursive union does not overflow and gets wrapped with | null
    const loopUnion = checkProperty(envelope, "loop", true, "Union").type;
    expect(checkNullableUnion(runner.program, loopUnion)).toBe(true);
    const loopRecord = getNonNullableType(
      checkProperty(envelope, "loopRecord", true, "Union").type,
    );
    ok(loopRecord);
    deepStrictEqual(loopRecord.kind, "Model");
    ok(loopRecord.indexer?.value);
    expect(checkNullableUnion(runner.program, loopRecord.indexer.value)).toBe(true);
  });

  it("handles extends Record<T>, model is Record<T>, recursive discriminated union records, and envelope-none null default", async () => {
    const [typeGraph, diag] = await compileAndDiagnoseWithRunner(
      runner,
      `
      model ExtendedTags extends Record<string> {}
      model IsTags is Record<string>;

      @discriminated
      union Tree {
        empty: null,
        branch: Branch,
      }
      model Branch {
        children?: Record<Tree>;
      }

      @discriminated(#{envelope: "none"})
      union NoEnvelopeWithNullDefault {
        a: { kind: "a" },
        null,
      }

      model IsTagsPatch is MergePatchUpdate<IsTags>;

      model Foo {
        ext?: ExtendedTags;
        isTags?: IsTags;
        tree?: Tree;
        noEnv?: NoEnvelopeWithNullDefault;
      }

      @patch op update(@body body: MergePatchUpdate<Foo>): Foo;
      @route("/is") @patch op updateIs(@body body: IsTagsPatch): IsTags;`,
    );
    expectDiagnosticEmpty(diag);
    const envelope = typeGraph[0].parameters?.body?.type;
    ok(envelope);
    deepStrictEqual(envelope.kind, "Model");

    // ext: ExtendedTags extends Record<string> -> baseModel indexer is string | null
    const ext = getNonNullableType(checkProperty(envelope, "ext", true, "Union").type);
    ok(ext);
    deepStrictEqual(ext.kind, "Model");
    ok(ext.baseModel?.indexer?.value);
    expect(checkNullableUnion(runner.program, ext.baseModel.indexer.value)).toBe(true);

    // isTags: IsTags is Record<string> -> indexer is string | null
    const isTags = getNonNullableType(checkProperty(envelope, "isTags", true, "Union").type);
    ok(isTags);
    deepStrictEqual(isTags.kind, "Model");
    ok(isTags.indexer?.value);
    expect(checkNullableUnion(runner.program, isTags.indexer.value)).toBe(true);

    // directIs: model IsTagsPatch is MergePatchUpdate<IsTags> -> indexer is string | null
    const directIs = typeGraph[1].parameters?.body?.type;
    ok(directIs);
    deepStrictEqual(directIs.kind, "Model");
    ok(directIs.indexer?.value);
    expect(checkNullableUnion(runner.program, directIs.indexer.value)).toBe(true);

    // tree: recursive @discriminated union still keeps | null on Branch.children record entries
    const treeUnion = checkProperty(envelope, "tree", true, "Union").type;
    expect(checkNullableUnion(runner.program, treeUnion)).toBe(true);
    const innerTree = getNonNullableType(treeUnion);
    ok(innerTree);
    deepStrictEqual(innerTree.kind, "Union");
    const branchVariant = innerTree.variants.get("branch")?.type;
    ok(branchVariant);
    deepStrictEqual(branchVariant.kind, "Model");
    const childrenRecord = getNonNullableType(
      checkProperty(branchVariant, "children", true, "Union").type,
    );
    ok(childrenRecord);
    deepStrictEqual(childrenRecord.kind, "Model");
    ok(childrenRecord.indexer?.value);
    expect(checkNullableUnion(runner.program, childrenRecord.indexer.value)).toBe(true);

    // noEnv: @discriminated(#{envelope: "none"}) with null default still keeps outer | null
    const noEnvUnion = checkProperty(envelope, "noEnv", true, "Union").type;
    expect(checkNullableUnion(runner.program, noEnvUnion)).toBe(true);
  });
});
