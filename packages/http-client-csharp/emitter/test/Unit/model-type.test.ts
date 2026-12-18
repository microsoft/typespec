vi.resetModules();

import { UsageFlags } from "@azure-tools/typespec-client-generator-core";
import type { TestHost } from "@typespec/compiler/testing";
import assert, { deepStrictEqual, ok, strictEqual } from "assert";
import { beforeEach, describe, it, vi } from "vitest";
import { createModel } from "../../src/lib/client-model-builder.js";
import { fromSdkType } from "../../src/lib/type-converter.js";
import type { InputModelType } from "../../src/type/input-type.js";
import {
  createCSharpSdkContext,
  createEmitterContext,
  createEmitterTestHost,
  typeSpecCompile,
} from "./utils/test-util.js";

describe("Explicit property flattening", () => {
  it("preserves TCGC explicit flatten intent", async () => {
    const host = await createEmitterTestHost();
    const program = await typeSpecCompile(
      `
      model Details { name: string; count: int32; }
      model Payload {
        @Legacy.flattenProperty properties: Details;
        unmarked: Details;
      }
      @post op roundTrip(@body body: Payload): Payload;
      `,
      host,
      { IsTCGCNeeded: true },
    );
    const context = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(context);
    const payload = root.models.find((model) => model.name === "Payload");
    ok(payload);
    strictEqual(
      payload.properties.find((property) => property.name === "properties")?.flatten,
      true,
    );
    strictEqual(
      payload.properties.find((property) => property.name === "unmarked")?.flatten,
      false,
    );
    const details = payload.properties.find((property) => property.name === "properties")?.type;
    strictEqual(details?.kind, "model");
    deepStrictEqual(
      (details as InputModelType).properties.map((property) => property.name),
      ["name", "count"],
    );
  });
});

describe("Union extends", () => {
  async function compileUnion(source: string, isSseNeeded = false) {
    const host = await createEmitterTestHost();
    const program = await typeSpecCompile(source, host, {
      Features: ["union-extends"],
      IsSseNeeded: isSseNeeded,
    });
    deepStrictEqual(
      program.diagnostics.filter((d) => d.severity === "error"),
      [],
    );
    const context = await createCSharpSdkContext(createEmitterContext(program));
    deepStrictEqual(
      context.diagnostics.filter((d) => d.severity === "error"),
      [],
    );
    const [root, diagnostics] = createModel(context);
    deepStrictEqual(diagnostics, []);
    return { context, root };
  }

  it.each(["kind", "petType"])(
    "uses the declared base and inline discriminator %s",
    async (discriminatorPropertyName) => {
      const { context, root } = await compileUnion(`
        model Named { name: string; }
        model Mammal extends Named {}
        model Cat extends Mammal { meow: boolean; }
        model Dog extends Named { bark: boolean; }
        @discriminated(#{ envelope: "none", discriminatorPropertyName: "${discriminatorPropertyName}" })
        union Pets extends Named { cat: Cat, dog: Dog }
        @post op echo(@body pet: Pets): Pets;
      `);
      const base = root.models.find((m) => m.name === "Named");
      ok(base);
      strictEqual(base.discriminatorProperty?.serializedName, discriminatorPropertyName);
      strictEqual(base.discriminatedSubtypes?.cat.name, "Cat");
      strictEqual(base.discriminatedSubtypes?.dog.name, "Dog");
      strictEqual(root.models.find((m) => m.name === "Cat")?.baseModel?.baseModel, base);
      strictEqual(root.models.find((m) => m.name === "Cat")?.discriminatorValue, "cat");
      const operation = [...context.__typeCache.operations.values()][0];
      strictEqual(operation.parameters.find((p) => p.kind === "body")?.type, base);
      strictEqual(operation.responses[0].bodyType, base);
    },
  );

  it.each([
    ["kind", "value"],
    ["type", "data"],
  ])("preserves the %s/%s envelope without reshaping payloads", async (tag, payload) => {
    const { context, root } = await compileUnion(`
      model Named { name: string; }
      model Mammal extends Named {}
      model Cat extends Mammal { meow: boolean; }
      model Dog extends Named { bark: boolean; }
      @discriminated(#{ discriminatorPropertyName: "${tag}", envelopePropertyName: "${payload}" })
      union Pets extends Named { feline: Cat, canine: Dog }
      @post op echo(@body pet: Pets): Pets;
      @route("/cat") @get op getCat(): Cat;
    `);
    const sdkUnion = context.sdkPackage.unions.find((t) => t.kind === "union");
    ok(sdkUnion?.kind === "union");
    const [union] = fromSdkType(context, sdkUnion);
    const base = root.models.find((m) => m.name === "Named");
    ok(base);
    strictEqual(union.baseModel, base);
    strictEqual(union.discriminatorPropertyName, tag);
    strictEqual(union.envelopePropertyName, payload);
    strictEqual(
      union.discriminatedSubtypes?.feline,
      root.models.find((m) => m.name === "Cat"),
    );
    strictEqual(
      union.discriminatedSubtypes?.canine,
      root.models.find((m) => m.name === "Dog"),
    );
    strictEqual(base.discriminatorProperty, undefined);
    strictEqual(root.models.find((m) => m.name === "Cat")?.discriminatorValue, undefined);
  });

  it("caches recursive enveloped unions before converting their payloads", async () => {
    const { context, root } = await compileUnion(`
      model Named { name: string; friend?: Pets; friends?: Pets[]; lookup?: Record<Pets>; }
      model Cat extends Named { meow: boolean; }
      @discriminated union Pets extends Named { cat: Cat }
      @post op echo(@body pet: Pets): Pets;
    `);
    const union = [...context.__typeCache.types.values()].find((t) => t.kind === "union");
    ok(union);
    const base = root.models.find((m) => m.name === "Named");
    strictEqual(base?.properties.find((p) => p.name === "friend")?.type, union);
  });

  it.each(["cat: Cat, Dog", "cat: Cat, other: Cat", "cat: Cat, base: Named"])(
    "keeps unsupported envelope alternatives as raw data: %s",
    async (variants) => {
      const { context } = await compileUnion(`
        model Named { name: string; }
        model Cat extends Named { meow: boolean; }
        model Dog extends Named { bark: boolean; }
        @discriminated union Pets extends Named { ${variants} }
        @post op echo(@body pet: Pets): Pets;
      `);
      const sdkUnion = context.sdkPackage.unions.find((t) => t.kind === "union");
      ok(sdkUnion?.kind === "union");
      const [union] = fromSdkType(context, sdkUnion);
      strictEqual(union.baseModel, undefined);
      strictEqual(union.discriminatedSubtypes, undefined);
    },
  );

  it.each([
    ["@discriminated", "", "extends Named"],
    ["", "extends Named", "extends Named"],
    ["@discriminated", "extends Named", ""],
  ])("does not infer polymorphism for %s / %s / %s", async (decorator, constraint, inheritance) => {
    const { context } = await compileUnion(`
      model Named { name: string; }
      model Cat ${inheritance} { ${inheritance ? "" : "name: string;"} meow: boolean; }
      model Dog ${inheritance} { ${inheritance ? "" : "name: string;"} bark: boolean; }
      ${decorator} union Pets ${constraint} { cat: Cat, dog: Dog }
      @post op echo(@body pet: Pets): Pets;
    `);
    const sdkUnion = context.sdkPackage.unions.find((t) => t.kind === "union");
    ok(sdkUnion?.kind === "union");
    const [union] = fromSdkType(context, sdkUnion);
    strictEqual(union.baseModel, undefined);
    strictEqual(union.discriminatedSubtypes, undefined);
  });

  describe("SSE events", () => {
    async function getEventsUnion(source: string) {
      const { context, root } = await compileUnion(source, true);
      const operation = [...context.__typeCache.operations.values()][0];
      const bodyType = operation.responses[0].bodyType;
      ok(bodyType?.kind === "streaming");
      ok(bodyType.valueType.kind === "union");
      return { union: bodyType.valueType, root };
    }

    it("maps event types to variants of the declared base", async () => {
      const { union, root } = await getEventsUnion(`
        model ResponseEvent { sequence: int32; }
        model ResponseCreated extends ResponseEvent { id: string; }
        model Intermediate extends ResponseEvent {}
        model ResponseDelta extends Intermediate { delta: string; }
        @events
        union ResponseEvents extends ResponseEvent {
          @Events.contentType("application/json")
          responseCreated: ResponseCreated,
          @Events.contentType("application/json")
          responseDelta: ResponseDelta,
          @Events.contentType("application/json")
          ResponseDelta,
        }
        op receive(): SSEStream<ResponseEvents>;
      `);
      const base = root.models.find((m) => m.name === "ResponseEvent");
      ok(base);
      strictEqual(union.baseModel, base);
      deepStrictEqual(Object.keys(union.discriminatedSubtypes ?? {}), [
        "responseCreated",
        "responseDelta",
        "message",
      ]);
      strictEqual(
        union.discriminatedSubtypes?.responseCreated,
        root.models.find((m) => m.name === "ResponseCreated"),
      );
      strictEqual(
        union.discriminatedSubtypes?.message,
        root.models.find((m) => m.name === "ResponseDelta"),
      );
      strictEqual(union.discriminatorPropertyName, undefined);
      strictEqual(union.envelopePropertyName, undefined);
      strictEqual(base.discriminatorProperty, undefined);
    });

    it.each([
      ["no extends clause", "", "extends Named", "application/json", ""],
      ["structural variants", "extends Named", "", "application/json", ""],
      ["a non-JSON payload", "extends Named", "extends Named", "text/plain", ""],
      ["an envelope payload", "extends Named", "extends Named", "application/json", "@data"],
      ["duplicate event types", "extends Named", "extends Named", "application/json", "dup"],
    ])(
      "keeps the existing representation for %s",
      async (_, constraint, inheritance, contentType, variant) => {
        const { union } = await getEventsUnion(`
          model Named { name: string; }
          model Cat ${inheritance} { ${inheritance ? "" : "name: string;"} meow: boolean; }
          model Dog ${inheritance} { ${inheritance ? "" : "name: string;"} bark: boolean; }
          model Wrapper ${inheritance} { ${inheritance ? "" : "name: string;"} @Events.contentType("application/json") @data payload: Cat; }
          @events
          union PetEvents ${constraint} {
            @Events.contentType("${contentType}")
            cat: Cat,
            ${variant === "@data" ? `@Events.contentType("application/json") wrapped: Wrapper,` : `@Events.contentType("application/json") dog: Dog,`}
            ${variant === "dup" ? `@Events.contentType("application/json") Dog, @Events.contentType("application/json") Cat,` : ""}
          }
          op receive(): SSEStream<PetEvents>;
        `);
        strictEqual(union.baseModel, undefined);
        strictEqual(union.discriminatedSubtypes, undefined);
      },
    );
  });
});

describe("Request-context constructor requirements", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  const resource = `
    model Resource {
      title: string;
      @visibility(Lifecycle.Read, Lifecycle.Update) state: string;
      @visibility(Lifecycle.Read, Lifecycle.Create) initialValue: string;
      @visibility(Lifecycle.Read) id: string;
      optionalValue?: string;
    }
  `;

  it.each([
    ["@post", ["title", "initialValue"]],
    ["@put", ["title"]],
    ["@patch", ["title", "state"]],
    [
      '#suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."\n@patch(#{ implicitOptionality: true })',
      [],
    ],
    ["@patch(#{ implicitOptionality: false })", ["title", "state"]],
    ["@parameterVisibility(Lifecycle.Update) @post", ["title", "state"]],
    ["@parameterVisibility(Lifecycle.Create) @put", ["title", "initialValue"]],
    ["@parameterVisibility(Lifecycle.Create, Lifecycle.Update) @post", ["title"]],
    ["@parameterVisibility(Lifecycle.Create) @patch", ["title", "initialValue"]],
  ])("uses effective contracts for %s", async (decorators, expectedRequired) => {
    const program = await typeSpecCompile(
      `${resource} ${decorators} op send(@body body: Resource): Resource;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    const model = root.models.find((m) => m.name === "Resource")!;
    deepStrictEqual(
      model.properties
        .filter((p) => !p.optional && !p.readOnly && p.requiredInConstructor !== false)
        .map((p) => p.name),
      expectedRequired,
    );
    deepStrictEqual(
      model.properties.map((p) => [p.name, p.optional, p.readOnly]),
      [
        ["title", false, false],
        ["state", false, false],
        ["initialValue", false, false],
        ["id", false, true],
        ["optionalValue", true, false],
      ],
    );
  });

  it("intersects separate request contexts without including responses", async () => {
    const program = await typeSpecCompile(
      `${resource}
       @route("/create") @post op create(@body body: Resource): Resource;
       @route("/update") @parameterVisibility(Lifecycle.Update) @put
       op update(@body body: Resource): Resource;
       @route("/read") @get op read(): Resource;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    const model = root.models.find((m) => m.name === "Resource")!;
    deepStrictEqual(
      model.properties
        .filter((p) => !p.optional && !p.readOnly && p.requiredInConstructor !== false)
        .map((p) => p.name),
      ["title"],
    );
  });

  it("propagates PATCH to nested and inherited models but not collection items", async () => {
    const program = await typeSpecCompile(
      `
       model Base { baseValue: string; }
       model Child extends Base { value: string; child?: Child; }
       model Item { value: string; }
       model Envelope { child: Child; items: Item[]; values: Record<Item>; }
       #suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
       @patch(#{ implicitOptionality: true }) op update(@body body: Envelope): void;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    for (const name of ["Envelope", "Base", "Child"]) {
      const model = root.models.find((m) => m.name === name)!;
      ok(model);
      for (const property of model.properties.filter((p) => !p.optional)) {
        strictEqual(property.requiredInConstructor, false, `${name}.${property.name}`);
      }
    }
    const item = root.models.find((m) => m.name === "Item")!;
    ok(item);
    strictEqual(item.properties[0].requiredInConstructor, undefined);
  });

  it("does not relax a nested model for an invisible reference", async () => {
    const program = await typeSpecCompile(
      `
       model Child { value: string; }
       model Envelope { @visibility(Lifecycle.Create) child: Child; title: string; }
       @route("/create") @post op create(@body body: Envelope): void;
       #suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
       @route("/update") @patch(#{ implicitOptionality: true }) op update(@body body: Envelope): void;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    const child = root.models.find((m) => m.name === "Child")!;
    ok(child);
    strictEqual(child.properties[0].requiredInConstructor, undefined);
  });

  it.each([
    { includeBaseRequest: false, rename: false },
    { includeBaseRequest: true, rename: false },
    { includeBaseRequest: false, rename: true },
    { includeBaseRequest: true, rename: true },
  ])(
    "does not propagate shadowed inherited references (%o)",
    async ({ includeBaseRequest, rename }) => {
      const program = await typeSpecCompile(
        `
         model Child { value: string; }
         model Base { child: Child; }
         model Middle extends Base {}
         model Envelope extends Middle {
           ${rename ? '@clientName("renamedChild", "csharp")' : ""}
           @visibility(Lifecycle.Create) child: Child;
           title: string;
         }
         #suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
         @route("/update") @patch(#{ implicitOptionality: true }) op update(@body body: Envelope): void;
         @route("/create") @post op create(@body body: Envelope): void;
         ${
           includeBaseRequest
             ? `#suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
                @route("/base") @patch(#{ implicitOptionality: true }) op updateBase(@body body: Base): void;`
             : ""
         }`,
        runner,
        { IsTCGCNeeded: true },
      );
      strictEqual(program.diagnostics.length, 0);
      const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
      const [root] = createModel(sdkContext);
      ok(
        root.models
          .find((m) => m.name === "Envelope")!
          .properties.some((p) => p.name === (rename ? "renamedChild" : "child")),
      );
      const child = root.models.find((m) => m.name === "Child")!;
      strictEqual(
        child.properties[0].requiredInConstructor,
        includeBaseRequest ? false : undefined,
      );
    },
  );

  it("preserves required non-body parameters embedded in a body root", async () => {
    const program = await typeSpecCompile(
      `
       model Resource { value: string; @header requiredHeader: string; @query requiredQuery: string; }
       @post op send(@bodyRoot body: Resource): void;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    const model = root.models.find((m) => m.name === "Resource")!;
    ok(model);
    for (const property of model.properties) {
      strictEqual(property.requiredInConstructor, undefined, property.name);
    }
  });

  it.each([false, true])(
    "preserves override identity independently of SDK names (%s)",
    async (rename) => {
      const program = await typeSpecCompile(
        `
       model Base { value: string; }
       model Resource extends Base {
         ${rename ? '@clientName("renamedValue", "csharp")' : ""}
         @visibility(Lifecycle.Create) value: string;
       }
       @put op send(@body body: Resource): void;`,
        runner,
        { IsTCGCNeeded: true },
      );
      strictEqual(program.diagnostics.length, 0);
      const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
      const [root] = createModel(sdkContext);
      const property = root.models.find((m) => m.name === "Resource")!.properties[0];
      strictEqual(property.name, rename ? "renamedValue" : "value");
      strictEqual(
        "originalName" in property ? property.originalName : undefined,
        rename ? "value" : undefined,
      );
      strictEqual(property.requiredInConstructor, false);
    },
  );

  it.each([false, true])(
    "does not visit sibling subtypes through an ancestor (base request: %s)",
    async (includeBaseRequest) => {
      const program = await typeSpecCompile(
        `
         @discriminator("kind") model Pet { kind: string; }
         model Cat extends Pet { kind: "cat"; catValue: string; }
         model Dog extends Pet { kind: "dog"; dogValue: string; }
         #suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
         @route("/cat") @patch(#{ implicitOptionality: true }) op updateCat(@body body: Cat): void;
         @route("/dog") @post op createDog(@body body: Dog): void;
         ${
           includeBaseRequest
             ? `#suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
                @route("/pet") @patch(#{ implicitOptionality: true }) op updatePet(@body body: Pet): void;`
             : ""
         }`,
        runner,
      );
      strictEqual(program.diagnostics.length, 0);
      const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
      const [root] = createModel(sdkContext);
      const cat = root.models.find((m) => m.name === "Cat")!;
      const dog = root.models.find((m) => m.name === "Dog")!;
      strictEqual(cat.properties.find((p) => p.name === "catValue")!.requiredInConstructor, false);
      strictEqual(
        dog.properties.find((p) => p.name === "dogValue")!.requiredInConstructor,
        includeBaseRequest ? false : undefined,
      );
    },
  );

  it.each(["body", "bodyRoot"])(
    "honors metadata treatment within @%s and across request contexts",
    async (bodyDecorator) => {
      const program = await typeSpecCompile(
        `
         model Child { value: string; }
         model Resource {
           value: string;
           #suppress "@typespec/http/metadata-ignored" "Testing explicit body metadata."
           @header requiredHeader: string;
           #suppress "@typespec/http/metadata-ignored" "Testing explicit body metadata."
           @query requiredQuery: string;
           @bodyIgnore ignored: Child;
         }
         #suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
         @route("/root") @patch(#{ implicitOptionality: true }) op updateRoot(@bodyRoot body: Resource): void;
         #suppress "@typespec/http/deprecated-implicit-optionality" "Testing legacy partial PATCH."
         @route("/other") @patch(#{ implicitOptionality: true }) op updateOther(@${bodyDecorator} body: Resource): void;
         @route("/child") @post op createChild(@body body: Child): void;`,
        runner,
      );
      strictEqual(program.diagnostics.length, 0);
      const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
      const [root] = createModel(sdkContext);
      const model = root.models.find((m) => m.name === "Resource")!;
      for (const name of ["requiredHeader", "requiredQuery", "ignored"]) {
        strictEqual(
          model.properties.find((p) => p.name === name)!.requiredInConstructor,
          name === "ignored" || bodyDecorator === "body" ? false : undefined,
          name,
        );
      }
      const child = root.models.find((m) => m.name === "Child")!;
      strictEqual(
        child.properties[0].requiredInConstructor,
        bodyDecorator === "body" ? false : undefined,
      );
    },
  );

  it("omits ignored body-root fields without relaxing their types or HTTP parameters", async () => {
    const program = await typeSpecCompile(
      `
       model Child { value: string; }
       model Resource {
         value: string;
         @header requiredHeader: string;
         @query requiredQuery: string;
         @bodyIgnore ignored: Child;
       }
       @post op create(@bodyRoot body: Resource): void;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    const model = root.models.find((m) => m.name === "Resource")!;
    strictEqual(model.properties.find((p) => p.name === "ignored")!.requiredInConstructor, false);
    for (const name of ["value", "requiredHeader", "requiredQuery"]) {
      strictEqual(
        model.properties.find((p) => p.name === name)!.requiredInConstructor,
        undefined,
        name,
      );
    }
    const child = root.models.find((m) => m.name === "Child")!;
    strictEqual(child.properties[0].requiredInConstructor, undefined);
  });

  it("uses the effective visibility of a redeclared inherited property", async () => {
    const program = await typeSpecCompile(
      `
       model Base { value: string; }
       model Derived extends Base { @visibility(Lifecycle.Create) value: string; }
       @put op send(@body body: Derived): void;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    strictEqual(
      root.models.find((m) => m.name === "Base")!.properties[0].requiredInConstructor,
      undefined,
    );
    strictEqual(
      root.models.find((m) => m.name === "Derived")!.properties[0].requiredInConstructor,
      false,
    );
  });

  it("uses only request contexts for a model also returned by other operations", async () => {
    const program = await typeSpecCompile(
      `${resource}
       @route("/create") @post op create(@body body: Resource): void;
       @route("/read") @get op read(): Resource;`,
      runner,
    );
    strictEqual(program.diagnostics.length, 0);
    const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
    const [root] = createModel(sdkContext);
    const model = root.models.find((m) => m.name === "Resource")!;
    ok(model);
    strictEqual(
      model.properties.find((p) => p.name === "initialValue")!.requiredInConstructor,
      undefined,
    );
  });
});

describe("Discriminator property", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it.each([undefined, "", 'Use "Current" instead.\nSee C:\\sdk.'])(
    "preserves property deprecation metadata: %s",
    async (message) => {
      const directive = message === undefined ? "" : `#deprecated ${JSON.stringify(message)}`;
      const program = await typeSpecCompile(
        `model ExampleOptions {
           ${directive}
           legacy?: string;
           replacement?: string;
         }
         @get op read(): ExampleOptions;`,
        runner,
      );
      const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
      const [root] = createModel(sdkContext);
      const properties = root.models.find((m) => m.name === "ExampleOptions")!.properties;
      strictEqual(properties.find((p) => p.name === "legacy")?.deprecation, message);
      strictEqual(properties.find((p) => p.name === "replacement")?.deprecation, undefined);
    },
  );

  it.each([undefined, "", 'Use "Current" instead.\nSee C:\\sdk.'])(
    "preserves model and enum deprecation metadata: %s",
    async (message) => {
      const directive = message === undefined ? "" : `#deprecated ${JSON.stringify(message)}`;
      const program = await typeSpecCompile(
        `${directive}
         enum LegacyChoice { one, two }
         ${directive}
         model Legacy { choice: LegacyChoice; }
         #suppress "deprecated" "Testing deprecated model references."
         @get op read(): Legacy;`,
        runner,
      );
      const sdkContext = await createCSharpSdkContext(createEmitterContext(program));
      const [root] = createModel(sdkContext);
      strictEqual(root.models.find((m) => m.name === "Legacy")?.deprecation, message);
      strictEqual(root.enums.find((e) => e.name === "LegacyChoice")?.deprecation, message);
    },
  );

  it("Base model has discriminator property", async () => {
    const program = await typeSpecCompile(
      `
@doc("The base Pet model")
@discriminator("kind")
model Pet {
    @doc("The name of the pet")
    name: string;
}

@doc("The cat")
model Cat extends Pet {
    kind: "cat";

    @doc("Meow")
    meow: string;
}

@doc("The dog")
model Dog extends Pet {
    kind: "dog";

    @doc("Woof")
    woof: string;
}

op test(@body input: Pet): Pet;
`,
      runner,
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const petModel = models.find((m) => m.name === "Pet");
    const catModel = models.find((m) => m.name === "Cat");
    const dogModel = models.find((m) => m.name === "Dog");
    // assert the discriminator property name
    deepStrictEqual("kind", petModel?.discriminatorProperty?.name);
    // assert we have a property corresponding to the discriminator property above on the base model
    const discriminatorProperty = petModel?.properties.find(
      (p) => p === petModel?.discriminatorProperty,
    );
    ok(discriminatorProperty);
    strictEqual(discriminatorProperty.kind, "property");
    strictEqual(discriminatorProperty.name, "kind");
    strictEqual(discriminatorProperty.serializedName, "kind");
    strictEqual(discriminatorProperty.type.kind, "string");
    strictEqual(discriminatorProperty.optional, false);
    strictEqual(discriminatorProperty.readOnly, false);
    strictEqual(discriminatorProperty.discriminator, true);
    // assert we will NOT have a DiscriminatorProperty on the derived models
    assert(
      catModel?.discriminatorProperty === undefined,
      "Cat model should not have the discriminator property",
    );
    assert(
      dogModel?.discriminatorProperty === undefined,
      "Dog model should not have the discriminator property",
    );
    // assert we will NOT have a property corresponding to the discriminator property on the derived models
    const catDiscriminatorProperty = catModel?.properties.find(
      (p) => p === petModel?.discriminatorProperty,
    );
    const dogDiscriminatorProperty = dogModel?.properties.find(
      (p) => p === petModel?.discriminatorProperty,
    );
    assert(
      catDiscriminatorProperty === undefined,
      "Cat model should not have the discriminator property in the properties list",
    );
    assert(
      dogDiscriminatorProperty === undefined,
      "Dog model should not have the discriminator property in the properties list",
    );
  });

  it("Discriminator property is enum with no enum value defined", async () => {
    const program = await typeSpecCompile(
      `
        @doc("The pet kind")
        enum PetKind {
            Cat,
            Dog,
        }
        @doc("The base Pet model")
        @discriminator("kind")
        model Pet {
            @doc("The kind of the pet")
            kind: PetKind;
            @doc("The name of the pet")
            name: string;
        }

        @doc("The cat")
        model Cat extends Pet{
            kind: PetKind.Cat;

            @doc("Meow")
            meow: string;
        }

        @doc("The dog")
        model Dog extends Pet{
            kind: PetKind.Dog;

            @doc("Woof")
            woof: string;
        }

        op test(@body input: Pet): Pet;
        `,
      runner,
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [codeModel] = createModel(sdkContext);
    const models = codeModel.models;
    const pet = models.find((m) => m.name === "Pet");
    assert(pet !== undefined);
    // assert the discriminator property name
    strictEqual("kind", pet?.discriminatorProperty?.name);
    // assert we have a property corresponding to the discriminator property above on the base model
    const discriminatorProperty = pet?.properties.find((p) => p === pet?.discriminatorProperty);
    ok(discriminatorProperty);
    strictEqual(discriminatorProperty.kind, "property");
    strictEqual(discriminatorProperty.name, "kind");
    strictEqual(discriminatorProperty.serializedName, "kind");
    strictEqual(discriminatorProperty.doc, "The kind of the pet");
    strictEqual(discriminatorProperty.type.kind, "enum");
    strictEqual(discriminatorProperty.type.name, "PetKind");
    strictEqual(discriminatorProperty.type.valueType.kind, "string");
    strictEqual(discriminatorProperty.optional, false);
    strictEqual(discriminatorProperty.readOnly, false);
    strictEqual(discriminatorProperty.discriminator, true);

    // verify derived model Cat
    const cat = models.find((m) => m.name === "Cat");
    assert(cat !== undefined);
    assert(cat.discriminatorValue === "Cat");
    assert(cat.baseModel === pet);
    // assert we will NOT have a DiscriminatorPropertyName on the derived models
    assert(
      cat.discriminatorProperty === undefined,
      "Cat model should not have the discriminator property",
    );
    // assert we will NOT have a property corresponding to the discriminator property on the derived models
    const catDiscriminatorProperty = cat.properties.find((p) => p === pet.discriminatorProperty);
    assert(
      catDiscriminatorProperty === undefined,
      "Cat model should not have the discriminator property in the properties list",
    );

    // verify derived model Dog
    const dog = models.find((m) => m.name === "Dog");
    assert(dog !== undefined);
    assert(dog.discriminatorValue === "Dog");
    assert(dog.baseModel === pet);
    // assert we will NOT have a DiscriminatorProperty on the derived models
    assert(
      dog.discriminatorProperty === undefined,
      "Dog model should not have the discriminator property",
    );
    // assert we will NOT have a property corresponding to the discriminator property on the derived models
    const dogDiscriminatorProperty = dog.properties.find((p) => p === pet.discriminatorProperty);
    assert(
      dogDiscriminatorProperty === undefined,
      "Dog model should not have the discriminator property in the properties list",
    );
  });

  it("Discriminator property is enum with enum value defined", async () => {
    const program = await typeSpecCompile(
      `
        @doc("The pet kind")
        enum PetKind {
            Cat : "cat",
            Dog : "dog",
        }
        @doc("The base Pet model")
        @discriminator("kind")
        model Pet {
            @doc("The kind of the pet")
            kind: PetKind;
            @doc("The name of the pet")
            name: string;
        }

        @doc("The cat")
        model Cat extends Pet{
            kind: PetKind.Cat;

            @doc("Meow")
            meow: string;
        }

        @doc("The dog")
        model Dog extends Pet{
            kind: PetKind.Dog;

            @doc("Woof")
            woof: string;
        }

        op test(@body input: Pet): Pet;
        `,
      runner,
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [codeModel] = createModel(sdkContext);
    const models = codeModel.models;
    const pet = models.find((m) => m.name === "Pet");
    assert(pet !== undefined);
    // assert the discriminator property name
    strictEqual("kind", pet?.discriminatorProperty?.name);
    // assert we have a property corresponding to the discriminator property above on the base model
    const discriminatorProperty = pet?.properties.find((p) => p === pet?.discriminatorProperty);
    ok(discriminatorProperty);
    strictEqual(discriminatorProperty.kind, "property");
    strictEqual(discriminatorProperty.name, "kind");
    strictEqual(discriminatorProperty.serializedName, "kind");
    strictEqual(discriminatorProperty.doc, "The kind of the pet");
    strictEqual(discriminatorProperty.type.kind, "enum");
    strictEqual(discriminatorProperty.type.name, "PetKind");
    strictEqual(discriminatorProperty.type.valueType.kind, "string");
    strictEqual(discriminatorProperty.optional, false);
    strictEqual(discriminatorProperty.readOnly, false);
    strictEqual(discriminatorProperty.discriminator, true);

    // verify derived model Cat
    const cat = models.find((m) => m.name === "Cat");
    assert(cat !== undefined);
    assert(cat.discriminatorValue === "cat");
    assert(cat.baseModel === pet);
    // assert we will NOT have a DiscriminatorPropertyName on the derived models
    assert(
      cat.discriminatorProperty === undefined,
      "Cat model should not have the discriminator property",
    );
    // assert we will NOT have a property corresponding to the discriminator property on the derived models
    const catDiscriminatorProperty = cat.properties.find((p) => p === pet.discriminatorProperty);
    assert(
      catDiscriminatorProperty === undefined,
      "Cat model should not have the discriminator property in the properties list",
    );

    // verify derived model Dog
    const dog = models.find((m) => m.name === "Dog");
    assert(dog !== undefined);
    assert(dog.discriminatorValue === "dog");
    assert(dog.baseModel === pet);
    // assert we will NOT have a DiscriminatorProperty on the derived models
    assert(
      dog.discriminatorProperty === undefined,
      "Dog model should not have the discriminator property name",
    );
    // assert we will NOT have a property corresponding to the discriminator property on the derived models
    const dogDiscriminatorProperty = dog.properties.find((p) => p === pet.discriminatorProperty);
    assert(
      dogDiscriminatorProperty === undefined,
      "Dog model should not have the discriminator property in the properties list",
    );
  });
});

describe("Additional Properties property should work with extends syntax", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("Model extends Record should have additional properties property", async () => {
    const program = await typeSpecCompile(
      `
@doc("Extends Record<unknown>")
model ExtendsUnknown extends Record<unknown> {
    @doc("The name.")
    name: string;
}

@doc("Extends Record<string>")
model ExtendsString extends Record<string> {
    @doc("The name.")
    name: string;
}

@doc("Extends Record<int32>")
model ExtendsInt32 extends Record<int32> {
    @doc("The name.")
    name: int32;
}

@doc("Extends Record<Foo>")
model ExtendsFoo extends Record<Foo> {
    @doc("The name.")
    name: Foo;
}

@doc("Extends Record<Foo[]>")
model ExtendsFooArray extends Record<Foo[]> {
    @doc("The name.")
    name: Foo[];
}

@doc("The Foo")
model Foo {
    @doc("The name.")
    name: string;
}

@route("/op1")
op op1(@body body: ExtendsUnknown): ExtendsUnknown;

@route("/op2")
op op2(@body body: ExtendsString): ExtendsString;

@route("/op3")
op op3(@body body: ExtendsInt32): ExtendsInt32;

@route("/op4")
op op4(@body body: ExtendsFoo): ExtendsFoo;

@route("/op5")
op op5(@body body: ExtendsFooArray): ExtendsFooArray;
`,
      runner,
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const extendsUnknownModel = models.find((m) => m.name === "ExtendsUnknown");
    const extendsStringModel = models.find((m) => m.name === "ExtendsString");
    const extendsInt32Model = models.find((m) => m.name === "ExtendsInt32");
    const extendsFooModel = models.find((m) => m.name === "ExtendsFoo");
    const extendsFooArrayModel = models.find((m) => m.name === "ExtendsFooArray");
    const fooModel = models.find((m) => m.name === "Foo");
    ok(extendsUnknownModel);
    ok(extendsStringModel);
    ok(extendsInt32Model);
    ok(extendsFooModel);
    ok(extendsFooArrayModel);
    // assert the inherited dictionary type is expected
    strictEqual(extendsUnknownModel.additionalProperties?.kind, "unknown");

    strictEqual(extendsStringModel.additionalProperties?.kind, "string");

    strictEqual(extendsInt32Model.additionalProperties?.kind, "int32");

    deepStrictEqual(extendsFooModel.additionalProperties, fooModel);

    strictEqual(extendsFooArrayModel.additionalProperties?.kind, "array");
    deepStrictEqual(extendsFooArrayModel.additionalProperties.valueType, fooModel);
  });
});

describe("Additional Properties property should work with is syntax", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("Model is Record should have additional properties property", async () => {
    const program = await typeSpecCompile(
      `
@doc("Is Record<unknown>")
model IsUnknown is Record<unknown> {
    @doc("The name.")
    name: string;
}

@doc("Is Record<string>")
model IsString is Record<string> {
    @doc("The name.")
    name: string;
}

@doc("Is Record<int32>")
model IsInt32 is Record<int32> {
    @doc("The name.")
    name: int32;
}

@doc("Is Record<Foo>")
model IsFoo is Record<Foo> {
    @doc("The name.")
    name: Foo;
}

@doc("Is Record<Foo[]>")
model IsFooArray is Record<Foo[]> {
    @doc("The name.")
    name: Foo[];
}

@doc("The Foo")
model Foo {
    @doc("The name.")
    name: string;
}

@route("/op1")
op op1(@body body: IsUnknown): IsUnknown;

@route("/op2")
op op2(@body body: IsString): IsString;

@route("/op3")
op op3(@body body: IsInt32): IsInt32;

@route("/op4")
op op4(@body body: IsFoo): IsFoo;

@route("/op5")
op op5(@body body: IsFooArray): IsFooArray;
`,
      runner,
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const isUnknownModel = models.find((m) => m.name === "IsUnknown");
    const isStringModel = models.find((m) => m.name === "IsString");
    const isInt32Model = models.find((m) => m.name === "IsInt32");
    const isFooModel = models.find((m) => m.name === "IsFoo");
    const isFooArrayModel = models.find((m) => m.name === "IsFooArray");
    const fooModel = models.find((m) => m.name === "Foo");
    assert(isUnknownModel !== undefined);
    assert(isStringModel !== undefined);
    assert(isInt32Model !== undefined);
    assert(isFooModel !== undefined);
    assert(isFooArrayModel !== undefined);
    // assert the inherited dictionary type is expected
    strictEqual(isUnknownModel.additionalProperties?.kind, "unknown");

    strictEqual(isStringModel.additionalProperties?.kind, "string");

    strictEqual(isInt32Model.additionalProperties?.kind, "int32");

    deepStrictEqual(isFooModel.additionalProperties, fooModel);

    strictEqual(isFooArrayModel.additionalProperties?.kind, "array");
    deepStrictEqual(isFooArrayModel.additionalProperties.valueType, fooModel);
  });
});

describe("Empty models should be returned by tsp", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("Empty Model should be returned", async () => {
    const program = await typeSpecCompile(
      `
@doc("Empty model")
@usage(Usage.input)
@access(Access.public)
model Empty {
}

@route("/op1")
op op1(): void;
`,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const isEmptyModel = models.find((m) => m.name === "Empty");
    ok(isEmptyModel);
  });
});

describe("Spec with no operations should still compile", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("Model should be returned even though no operations", async () => {
    const program = await typeSpecCompile(
      `
@doc("Foo model")
@usage(Usage.output)
model Foo {
  Bar: string;
}

`,
      runner,
      { IsVersionNeeded: false, IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const model = models.find((m) => m.name === "Foo");
    ok(model);
    strictEqual(model?.properties.length, 1);
    strictEqual(model?.properties[0].name, "Bar");
    strictEqual(root.clients.length, 0);
  });
});

describe("Anonymous models should be included in library", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("Anonymous enum should be returned", async () => {
    const program = await typeSpecCompile(
      `
          model Animal {
            name: string;
            hair?:
              | string
              | "orange"
              | "black"
              | "white"
              | null
        }

          @post
          op anonymousBody(@body animal: Animal): void;
          `,
      runner,
      { IsVersionNeeded: false, IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    ok(root);

    // validate service method
    const serviceMethod = root.clients[0].methods[0];
    ok(serviceMethod);

    // validate the root model
    const animalModel = root.models.find((m) => m.name === "Animal");
    ok(animalModel);

    // validate the anonymous enum
    const anonymousEnum = root.enums.find((m) => m.name === "AnimalHair");
    ok(anonymousEnum);
  });
});

describe("Header property", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("Header property should be included in the model", async () => {
    const program = await typeSpecCompile(
      `
model HeaderModel {
    @header("x-foo")
    foo: string;

    bar: int32;
}

op testOperation(@bodyRoot body: HeaderModel): void;
`,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const isEmptyModel = models.find((m) => m.name === "HeaderModel");
    ok(isEmptyModel);

    const headerProperty = isEmptyModel?.properties.find((p) => p.name === "foo");
    ok(headerProperty);
    strictEqual(headerProperty.name, "foo");
    strictEqual(headerProperty.serializedName, "foo");
    strictEqual(headerProperty.type.kind, "string");
    strictEqual(headerProperty.optional, false);
    strictEqual(headerProperty.readOnly, false);

    strictEqual(root.clients.length, 1);
    const client = root.clients[0];
    strictEqual(client.methods.length, 1);

    const method = client.methods[0];
    ok(method);
    strictEqual(method.operation.parameters.length, 3);

    const fooParameter = method.operation.parameters.find((p) => p.name === "foo");
    ok(fooParameter);
    strictEqual(fooParameter.serializedName, "x-foo");
  });

  it("Header property should be included in the model if it's read-only", async () => {
    const program = await typeSpecCompile(
      `
model HeaderModel {
    @header("x-foo")
    @visibility(Lifecycle.Read)
    foo: string;

    bar: int32;
}

op testOperation(@bodyRoot body: HeaderModel): void;
`,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const isEmptyModel = models.find((m) => m.name === "HeaderModel");
    ok(isEmptyModel);

    const headerProperty = isEmptyModel?.properties.find((p) => p.name === "foo");
    ok(headerProperty);
    strictEqual(headerProperty.name, "foo");
    strictEqual(headerProperty.serializedName, "foo");
    strictEqual(headerProperty.type.kind, "string");
    strictEqual(headerProperty.optional, false);
    strictEqual(headerProperty.readOnly, true);
  });

  it("Header property should not be included in the model if visibility is none", async () => {
    const program = await typeSpecCompile(
      `
model HeaderModel {
    @header("x-foo")
    @invisible(Lifecycle)
    foo: string;

    bar: int32;
}

op testOperation(@bodyRoot body: HeaderModel): void;
`,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const isEmptyModel = models.find((m) => m.name === "HeaderModel");
    ok(isEmptyModel);

    const headerProperty = isEmptyModel?.properties.find((p) => p.name === "foo");
    strictEqual(undefined, headerProperty);
  });

  it("Header property should be included in the model if it has a default value", async () => {
    const program = await typeSpecCompile(
      `
model HeaderModel {
    @header("x-foo")
    foo: "cat";

    bar: int32;
}

op testOperation(@bodyRoot body: HeaderModel): void;
`,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    const isEmptyModel = models.find((m) => m.name === "HeaderModel");
    ok(isEmptyModel);

    const headerProperty = isEmptyModel?.properties.find((p) => p.name === "foo");
    ok(headerProperty);
    strictEqual(headerProperty.name, "foo");
    strictEqual(headerProperty.serializedName, "foo");
    strictEqual(headerProperty.type.kind, "constant");
    strictEqual(headerProperty.type.value, "cat");
    strictEqual(headerProperty.optional, false);
    strictEqual(headerProperty.readOnly, false);

    strictEqual(root.clients.length, 1);
    const client = root.clients[0];
    strictEqual(client.methods.length, 1);

    const method = client.methods[0];
    ok(method);
    strictEqual(method.operation.parameters.length, 3);

    const fooParameter = method.operation.parameters.find((p) => p.name === "foo");
    ok(fooParameter);
    strictEqual(fooParameter.serializedName, "x-foo");
  });
});

describe("typespec-client-generator-core: general decorators list", () => {
  let runner: TestHost;
  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("@name", async function () {
    const program = await typeSpecCompile(
      `
      @name("XmlBook")
      model Book {
        content: string;
      }

      op test(): Book;
      `,
      runner,
      { IsTCGCNeeded: true, IsXmlNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;
    strictEqual(models.length, 1);
    deepStrictEqual(models[0].decorators, [
      {
        name: "TypeSpec.Xml.@name",
        arguments: {
          name: "XmlBook",
        },
      },
    ]);
  });
});

describe("Access decorator on enums", () => {
  let runner: TestHost;
  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("@access decorator should set correct access on enum", async function () {
    const program = await typeSpecCompile(
      `
      @access(Access.internal)
      enum Color {
        Red: "red",
        Blue: "blue", 
        Green: "green"
      }

      model TestModel {
        color: Color;
      }

      op test(@body input: TestModel): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const enums = root.enums;

    const colorEnum = enums.find((e) => e.name === "Color");
    ok(colorEnum);
    strictEqual(colorEnum.access, "internal");
    strictEqual(colorEnum.usage, UsageFlags.Input | UsageFlags.Json);
    strictEqual(colorEnum.values.length, 3);
  });

  it("enum without @access decorator should have undefined access", async function () {
    const program = await typeSpecCompile(
      `
      enum Color {
        Red: "red",
        Blue: "blue", 
        Green: "green"
      }

      model TestModel {
        color: Color;
      }

      op test(@body input: TestModel): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const enums = root.enums;

    const colorEnum = enums.find((e) => e.name === "Color");
    ok(colorEnum);
    strictEqual(colorEnum.access, undefined);
    strictEqual(colorEnum.values.length, 3);
  });

  it("@access decorator should set correct access on public enum", async function () {
    const program = await typeSpecCompile(
      `
      @access(Access.public)
      enum Status {
        Active: "active",
        Inactive: "inactive"
      }

      model TestModel {
        status: Status;
      }

      op test(@body input: TestModel): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const enums = root.enums;

    const statusEnum = enums.find((e) => e.name === "Status");
    ok(statusEnum);
    strictEqual(statusEnum.access, "public");
    strictEqual(statusEnum.values.length, 2);
  });
});

describe("Usage decorator on enums", () => {
  let runner: TestHost;
  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("@usage decorator should set correct usage on enum", async function () {
    const program = await typeSpecCompile(
      `
      @usage(Usage.input | Usage.json)
      enum Color {
        Red: "red",
        Blue: "blue", 
        Green: "green"
      }

      model TestModel {
        color: Color;
      }

      op test(@body input: TestModel): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const enums = root.enums;

    const colorEnum = enums.find((e) => e.name === "Color");
    ok(colorEnum);
    strictEqual(colorEnum.usage, UsageFlags.Input | UsageFlags.Json);
    strictEqual(colorEnum.values.length, 3);
  });

  it("enum without @usage decorator should have correct usage", async function () {
    const program = await typeSpecCompile(
      `
      enum Color {
        Red: "red",
        Blue: "blue", 
        Green: "green"
      }

      model TestModel {
        color: Color;
      }

      op test(@body input: TestModel): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const enums = root.enums;

    const colorEnum = enums.find((e) => e.name === "Color");
    ok(colorEnum);
    strictEqual(colorEnum.usage, UsageFlags.Input | UsageFlags.Json);
    strictEqual(colorEnum.values.length, 3);
  });
});

describe("XML serialization options", () => {
  let runner: TestHost;
  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("Model and property XML serializationOptions should be parsed correctly with XML content type operation", async function () {
    const program = await typeSpecCompile(
      `
      @name("XmlBook")
      model Book {
        @attribute
        id: int32;

        @name("BookName")
        title: string;

        @unwrapped
        authors: string[];

        content: string;
      }

      @route("/books")
      @post
      op createBook(@header contentType: "application/xml", @body book: Book): Book;
      `,
      runner,
      { IsTCGCNeeded: true, IsXmlNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;

    const bookModel = models.find((m) => m.name === "Book");
    ok(bookModel);
    ok(bookModel.serializationOptions);
    ok(bookModel.serializationOptions.xml);
    strictEqual(bookModel.serializationOptions.xml.name, "XmlBook");

    const idProperty = bookModel.properties.find((p) => p.name === "id");
    ok(idProperty);
    ok(idProperty.serializationOptions);
    ok(idProperty.serializationOptions.xml);
    strictEqual(idProperty.serializationOptions.xml.name, "id");
    strictEqual(idProperty.serializationOptions.xml.attribute, true);
    strictEqual(idProperty.serializationOptions.xml.unwrapped, false);

    const titleProperty = bookModel.properties.find((p) => p.name === "title");
    ok(titleProperty);
    ok(titleProperty.serializationOptions);
    ok(titleProperty.serializationOptions.xml);
    strictEqual(titleProperty.serializationOptions.xml.name, "BookName");
    strictEqual(titleProperty.serializationOptions.xml.attribute, false);
    strictEqual(titleProperty.serializationOptions.xml.unwrapped, false);

    const authorsProperty = bookModel.properties.find((p) => p.name === "authors");
    ok(authorsProperty);
    ok(authorsProperty.serializationOptions);
    ok(authorsProperty.serializationOptions.xml);
    strictEqual(authorsProperty.serializationOptions.xml.name, "authors");
    strictEqual(authorsProperty.serializationOptions.xml.attribute, false);
    strictEqual(authorsProperty.serializationOptions.xml.unwrapped, true);

    const contentProperty = bookModel.properties.find((p) => p.name === "content");
    ok(contentProperty);
    ok(contentProperty.serializationOptions);
    ok(contentProperty.serializationOptions.xml);
    strictEqual(contentProperty.serializationOptions.xml.name, "content");
    strictEqual(contentProperty.serializationOptions.xml.attribute, false);
    strictEqual(contentProperty.serializationOptions.xml.unwrapped, false);
  });

  it("Property with @name decorator should have correct serializedName from XML options", async function () {
    const program = await typeSpecCompile(
      `
      model XmlModel {
        @name("CustomElementName")
        elementValue: string;

        @attribute
        @name("attr")
        attributeValue: int32;
      }

      @route("/xml")
      @post
      op sendXml(@header contentType: "application/xml", @body data: XmlModel): void;
      `,
      runner,
      { IsTCGCNeeded: true, IsXmlNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;

    const xmlModel = models.find((m) => m.name === "XmlModel");
    ok(xmlModel);

    const elementProperty = xmlModel.properties.find((p) => p.name === "elementValue");
    ok(elementProperty);
    strictEqual(elementProperty.serializedName, "CustomElementName");
    ok(elementProperty.serializationOptions);
    ok(elementProperty.serializationOptions.xml);
    strictEqual(elementProperty.serializationOptions.xml.name, "CustomElementName");
    strictEqual(elementProperty.serializationOptions.xml.attribute, false);

    const attrProperty = xmlModel.properties.find((p) => p.name === "attributeValue");
    ok(attrProperty);
    strictEqual(attrProperty.serializedName, "attr");
    ok(attrProperty.serializationOptions);
    ok(attrProperty.serializationOptions.xml);
    strictEqual(attrProperty.serializationOptions.xml.name, "attr");
    strictEqual(attrProperty.serializationOptions.xml.attribute, true);
  });

  it("Array property should have itemsName in XML serializationOptions", async function () {
    const program = await typeSpecCompile(
      `
      model Item {
        name: string;
      }

      model Container {
        items: Item[];
      }

      @route("/container")
      @post
      op sendContainer(@header contentType: "application/xml", @body container: Container): void;
      `,
      runner,
      { IsTCGCNeeded: true, IsXmlNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const models = root.models;

    const containerModel = models.find((m) => m.name === "Container");
    ok(containerModel);

    // Validate items property has itemsName
    const itemsProperty = containerModel.properties.find((p) => p.name === "items");
    ok(itemsProperty);
    ok(itemsProperty.serializationOptions);
    ok(itemsProperty.serializationOptions.xml);
    strictEqual(itemsProperty.serializationOptions.xml.name, "items");
    ok(itemsProperty.serializationOptions.xml.itemsName);
    strictEqual(itemsProperty.serializationOptions.xml.itemsName, "Item");
  });

  it("Body parameter with file payload should have binary serializationOptions populated on the body type", async function () {
    const program = await typeSpecCompile(
      `
      model RawData extends File {
        contentType: "application/octet-stream";
        contents: bytes;
      }

      @route("/upload")
      @post
      op uploadRawData(@bodyRoot data: RawData): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);

    const method = root.clients[0].methods[0];
    ok(method);
    const bodyParam = method.operation.parameters.find((p) => p.kind === "body");
    ok(bodyParam);
    // The body parameter itself always has serializationOptions (tcgc populates
    // json/xml options from content types; for a binary file body neither is set).
    ok(bodyParam.serializationOptions);
    strictEqual(bodyParam.serializationOptions.json, undefined);
    strictEqual(bodyParam.serializationOptions.xml, undefined);
    // The body's model type carries the binary serialization options.
    const bodyType = bodyParam.type as InputModelType;
    ok(bodyType.serializationOptions);
    ok(bodyType.serializationOptions.binary);
    strictEqual(bodyType.serializationOptions.binary.isFile, true);
    // bytes contents → not text
    strictEqual(bodyType.serializationOptions.binary.isText, false);
    // contentTypes should be populated from the model's contentType property
    ok(bodyType.serializationOptions.binary.contentTypes);
    strictEqual(bodyType.serializationOptions.binary.contentTypes.length, 1);
    strictEqual(bodyType.serializationOptions.binary.contentTypes[0], "application/octet-stream");
    // filename should be populated for an Http.File-derived model
    ok(bodyType.serializationOptions.binary.filename);
    strictEqual(bodyType.serializationOptions.binary.filename.name, "filename");
  });

  it("Body parameter with JSON content type should have json serializationOptions populated", async function () {
    const program = await typeSpecCompile(
      `
      @route("/messages")
      @post
      op sendMessage(@header contentType: "application/json", @body message: string): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);

    const method = root.clients[0].methods[0];
    ok(method);
    const bodyParam = method.operation.parameters.find((p) => p.kind === "body");
    ok(bodyParam);
    ok(bodyParam.serializationOptions);
    ok(bodyParam.serializationOptions.json);
  });
});

describe("Test isExactName propagation", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("propagates isExactName from @clientName decorator with exact() on property", async () => {
    const program = await typeSpecCompile(
      `
        model Book {
          @clientName(Azure.ClientGenerator.Core.exact("snake_case_name"), "csharp")
          name: string;
        }

        op test(@body input: Book): Book;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const bookModel = root.models.find((m) => m.name === "Book");
    ok(bookModel);
    const nameProp = bookModel.properties.find((p) => p.name === "snake_case_name");
    ok(nameProp);
    strictEqual(nameProp.isExactName, true);
  });

  it("propagates isExactName from @clientName decorator with exact() on model", async () => {
    const program = await typeSpecCompile(
      `
        @clientName(Azure.ClientGenerator.Core.exact("my_exact_model"), "csharp")
        model Book {
          name: string;
        }

        op test(@body input: Book): Book;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const bookModel = root.models.find((m) => m.name === "my_exact_model");
    ok(bookModel);
    strictEqual(bookModel.isExactName, true);
  });

  it("does not set isExactName when @clientName decorator does not use exact()", async () => {
    const program = await typeSpecCompile(
      `
        model Book {
          @clientName("regularName")
          name: string;
        }

        op test(@body input: Book): Book;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const bookModel = root.models.find((m) => m.name === "Book");
    ok(bookModel);
    const nameProp = bookModel.properties.find((p) => p.name === "regularName");
    ok(nameProp);
    strictEqual(nameProp.isExactName, false);
  });

  it("propagates isExactName from @clientName decorator with exact() on enum", async () => {
    const program = await typeSpecCompile(
      `
        @clientName(Azure.ClientGenerator.Core.exact("my_exact_enum"), "csharp")
        enum Color {
          Red,
          Green,
          Blue,
        }

        op test(@body input: Color): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const colorEnum = root.enums.find((e) => e.name === "my_exact_enum");
    ok(colorEnum);
    strictEqual(colorEnum.isExactName, true);
  });

  it("propagates isExactName from @clientName decorator with exact() on union", async () => {
    const program = await typeSpecCompile(
      `
        @clientName(Azure.ClientGenerator.Core.exact("my_exact_union"), "csharp")
        union Color {
          string,
          "red",
          "green",
        }

        op test(@body input: Color): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const colorEnum = root.enums.find((e) => e.name === "my_exact_union");
    ok(colorEnum);
    strictEqual(colorEnum.isExactName, true);
  });

  it("propagates isExactName from @clientName decorator with exact() on an enum value", async () => {
    const program = await typeSpecCompile(
      `
        enum Color {
          Red,
          @clientName(Azure.ClientGenerator.Core.exact("snake_case_value"), "csharp")
          Green,
          Blue,
        }

        op test(@body input: Color): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const colorEnum = root.enums.find((e) => e.name === "Color");
    ok(colorEnum);
    const exactValue = colorEnum.values.find((v) => v.name === "snake_case_value");
    ok(exactValue);
    strictEqual(exactValue.isExactName, true);
    const regularValue = colorEnum.values.find((v) => v.name === "Red");
    ok(regularValue);
    strictEqual(regularValue.isExactName, false);
  });
});

describe("Test isFileType propagation", () => {
  let runner: TestHost;

  beforeEach(async () => {
    runner = await createEmitterTestHost();
  });

  it("sets isFileType on a multipart File part (model type)", async () => {
    const program = await typeSpecCompile(
      `
        model MultipartRequest {
          profileImage: HttpPart<File>;
        }

        @post
        @route("/upload")
        op upload(
          @header contentType: "multipart/form-data",
          @multipartBody body: MultipartRequest,
        ): NoContentResponse;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const requestModel = root.models.find((m) => m.name === "MultipartRequest");
    ok(requestModel);
    const fileProperty = requestModel.properties.find((p) => p.name === "profileImage");
    ok(fileProperty);
    strictEqual(fileProperty.type.kind, "model");
    strictEqual((fileProperty.type as InputModelType).isFileType, true);
  });

  it("does not mutate cached bytes types when marking a multipart bytes file part", async () => {
    const program = await typeSpecCompile(
      `
        model MultipartRequest {
          fileData: HttpPart<bytes>;
        }

        model JsonModel {
          rawBytes: bytes;
        }

        @post
        @route("/upload")
        op upload(
          @header contentType: "multipart/form-data",
          @multipartBody body: MultipartRequest,
        ): NoContentResponse;

        @post
        @route("/json")
        op sendJson(@body body: JsonModel): NoContentResponse;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);

    // The multipart file part carries the file flag on its (cloned) type.
    const requestModel = root.models.find((m) => m.name === "MultipartRequest");
    ok(requestModel);
    const fileProperty = requestModel.properties.find((p) => p.name === "fileData");
    ok(fileProperty);
    strictEqual(fileProperty.type.kind, "bytes");
    strictEqual((fileProperty.type as { isFileType?: boolean }).isFileType, true);

    // Invariant: no `bytes` type stored in the shared type cache should carry the file flag.
    // The flag lives only on the per-property clone, so mutating a cached instance (the bug)
    // would surface here.
    for (const cachedType of sdkContext.__typeCache.types.values()) {
      if (cachedType.kind === "bytes") {
        strictEqual(
          (cachedType as { isFileType?: boolean }).isFileType,
          undefined,
          "A cached bytes type was mutated with isFileType; file-ness must only be set on clones.",
        );
      }
    }

    // And the unrelated JSON bytes property must remain a plain (non-file) bytes type.
    const jsonModel = root.models.find((m) => m.name === "JsonModel");
    ok(jsonModel);
    const rawBytesProperty = jsonModel.properties.find((p) => p.name === "rawBytes");
    ok(rawBytesProperty);
    strictEqual(rawBytesProperty.type.kind, "bytes");
    strictEqual((rawBytesProperty.type as { isFileType?: boolean }).isFileType, undefined);
  });

  it("does not mutate cached model types when marking a multipart model file part", async () => {
    // Same invariant as the bytes case, but for model types: `fromSdkType` caches model
    // instances too, so a model used both as a multipart file part and elsewhere as a
    // non-file body must not have `isFileType` leaked onto the shared cached instance.
    const program = await typeSpecCompile(
      `
        model MyFile extends File {}

        model MultipartRequest {
          fileData: HttpPart<MyFile>;
        }

        @post
        @route("/upload")
        op upload(
          @header contentType: "multipart/form-data",
          @multipartBody body: MultipartRequest,
        ): NoContentResponse;

        // The same MyFile model is also used as a non-file body elsewhere.
        @post
        @route("/raw")
        op uploadRaw(@bodyRoot data: MyFile): NoContentResponse;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);

    // The multipart file part carries the file flag on its (cloned) type.
    const requestModel = root.models.find((m) => m.name === "MultipartRequest");
    ok(requestModel);
    const fileProperty = requestModel.properties.find((p) => p.name === "fileData");
    ok(fileProperty);
    strictEqual(fileProperty.type.kind, "model");
    strictEqual((fileProperty.type as InputModelType).isFileType, true);

    // Invariant: the `MyFile` model stored in the shared type cache must NOT be flipped to a
    // file type by the multipart usage. (The HTTP `File` base model is legitimately a file
    // type, so we only assert on `MyFile`.)
    for (const cachedType of sdkContext.__typeCache.types.values()) {
      if (cachedType.kind === "model" && cachedType.name === "MyFile") {
        strictEqual(
          (cachedType as InputModelType).isFileType,
          undefined,
          "A cached model type was mutated with isFileType; file-ness must only be set on clones.",
        );
      }
    }
  });

  it("sets isFileType on a multipart bytes part", async () => {
    const program = await typeSpecCompile(
      `
        model MultipartRequest {
          fileData: HttpPart<bytes>;
        }

        @post
        @route("/upload")
        op upload(
          @header contentType: "multipart/form-data",
          @multipartBody body: MultipartRequest,
        ): NoContentResponse;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const requestModel = root.models.find((m) => m.name === "MultipartRequest");
    ok(requestModel);
    const fileProperty = requestModel.properties.find((p) => p.name === "fileData");
    ok(fileProperty);
    strictEqual(fileProperty.type.kind, "bytes");
    strictEqual((fileProperty.type as { isFileType?: boolean }).isFileType, true);
  });

  it("sets isFileType on the element type of a multipart array of File parts", async () => {
    const program = await typeSpecCompile(
      `
        model MultipartRequest {
          files: HttpPart<File>[];
        }

        @post
        @route("/upload")
        op upload(
          @header contentType: "multipart/form-data",
          @multipartBody body: MultipartRequest,
        ): NoContentResponse;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const requestModel = root.models.find((m) => m.name === "MultipartRequest");
    ok(requestModel);
    const filesProperty = requestModel.properties.find((p) => p.name === "files");
    ok(filesProperty);
    strictEqual(filesProperty.type.kind, "array");
    strictEqual(filesProperty.type.valueType.kind, "model");
    strictEqual((filesProperty.type.valueType as InputModelType).isFileType, true);
  });

  it("does not set isFileType on a non-file multipart part", async () => {
    const program = await typeSpecCompile(
      `
        model MultipartRequest {
          name: HttpPart<string>;
        }

        @post
        @route("/upload")
        op upload(
          @header contentType: "multipart/form-data",
          @multipartBody body: MultipartRequest,
        ): NoContentResponse;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const requestModel = root.models.find((m) => m.name === "MultipartRequest");
    ok(requestModel);
    const nameProperty = requestModel.properties.find((p) => p.name === "name");
    ok(nameProperty);
    strictEqual((nameProperty.type as { isFileType?: boolean }).isFileType, undefined);
  });

  it("sets isFileType on the Http.File model itself", async () => {
    const program = await typeSpecCompile(
      `
        @route("/upload")
        @post
        op upload(@bodyRoot data: File): void;
      `,
      runner,
      { IsTCGCNeeded: true },
    );
    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const [root] = createModel(sdkContext);
    const method = root.clients[0].methods[0];
    ok(method);
    const bodyParam = method.operation.parameters.find((p) => p.kind === "body");
    ok(bodyParam);
    const bodyType = bodyParam.type as InputModelType;
    strictEqual(bodyType.kind, "model");
    strictEqual(bodyType.crossLanguageDefinitionId, "TypeSpec.Http.File");
    strictEqual(bodyType.isFileType, true);
  });
});
