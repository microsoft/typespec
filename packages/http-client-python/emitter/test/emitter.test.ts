import { expectDiagnostics, t } from "@typespec/compiler/testing";
import { expect, it } from "vitest";
import { EmitterTester, UnionExtendsEmitterTester, emitCodeModel } from "./test-host.js";

it("preserves numeric property names while fixing numeric enum members", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@typespec/http";
    using TypeSpec.Http;

    @service namespace Test;
    enum NumericNames {
      WEB_SEARCH_PREVIEW_2025_03_11: "web",
      DEFAULT_2024_11_15: "default",
      A2A: "a2a",
      int32: "int32",
      enumMemberV2Preview: "preview",
    }
    model NumericProperties {
      int32Property: int32;
      float32Property: float32;
      subscriptionResource1Name: string;
      names: NumericNames;
    }
    @get op read(): NumericProperties;
  `);

  expectDiagnostics(diagnostics, []);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      type: "enum",
      name: "NumericNames",
      values: expect.arrayContaining([
        expect.objectContaining({ name: "WEB_SEARCH_PREVIEW_2025_03_11" }),
        expect.objectContaining({ name: "DEFAULT_2024_11_15" }),
        expect.objectContaining({ name: "A2A" }),
        expect.objectContaining({ name: "INT32" }),
        expect.objectContaining({ name: "ENUM_MEMBER_V2_PREVIEW" }),
      ]),
    }),
  );
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      type: "model",
      name: "NumericProperties",
      properties: expect.arrayContaining([
        expect.objectContaining({ clientName: "int32_property" }),
        expect.objectContaining({ clientName: "float32_property" }),
        expect.objectContaining({ clientName: "subscription_resource1_name" }),
      ]),
    }),
  );
});

it("preserves an XML response body with the legacy bytes encoding", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@typespec/http";
    using TypeSpec.Http;

    @service namespace Test;
    @get op publishingProfile(): {
      @header("Content-Type") contentType: "application/xml";
      @bodyRoot @encode("bytes") body: bytes;
    };
  `);

  expectDiagnostics(diagnostics, []);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({ type: "bytes", encode: "bytes" }),
  );
});

it.each([undefined, false, true])(
  "propagates enable-sse-reconnect=%s to the Python generator",
  async (enabled) => {
    const { commandArgs, diagnostics } = await emitCodeModel(
      "@service namespace Test; op read(): string;",
      enabled === undefined ? {} : { "enable-sse-reconnect": enabled },
    );

    expectDiagnostics(diagnostics, []);
    expect(commandArgs["enable-sse-reconnect"]).toBe(enabled ?? false);
  },
);

it.each(["yes", "no", 2, {}, []])("rejects invalid enable-sse-reconnect=%s", async (value) => {
  const [, diagnostics] = await EmitterTester.compileAndDiagnose(
    "@service namespace Test; op read(): string;",
    {
      compilerOptions: {
        options: {
          "@typespec/http-client-python": {
            "emit-yaml-only": true,
            "enable-sse-reconnect": value,
          },
        },
      },
    },
  );

  expectDiagnostics(diagnostics, {
    code: "invalid-schema",
    message: /enable-sse-reconnect/,
  });
});

it("targets the service namespace when no SDK clients are found", async () => {
  const { diagnostics } = await emitCodeModel(t.code`
    #suppress "@typespec/http-client-python/no-sdk-clients" "This service intentionally has no client."
    @service namespace ${t.namespace("Service")} {}
  `);

  expectDiagnostics(diagnostics, []);
});

it("generates models when no service exists", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-client-generator-core";
    using Azure.ClientGenerator.Core;

    #suppress "@typespec/http-client-python/no-sdk-clients" "This model-only package intentionally has no client."
    @access(Access.public)
    @usage(Usage.input | Usage.output)
    @clientNamespace("Models")
    model Widget {}
  `);

  expectDiagnostics(diagnostics, []);
  // A model-only package has no clients but must still emit its models into the code model.
  expect(codeModel.clients).toHaveLength(0);
  expect(codeModel.types.some((type) => type.type === "model" && type.name === "Widget")).toBe(
    true,
  );
});

it.each([
  [
    "inherited",
    "model Cat extends PetBase { meow: boolean; } model Dog extends PetBase { bark: boolean; }",
  ],
  [
    "structurally compatible",
    "model Cat { name: string; meow: boolean; } model Dog { name: string; bark: boolean; }",
  ],
])("keeps an ordinary model-constrained union as a union with %s variants", async (_, models) => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;

      @service namespace Test;
      model PetBase { name: string; }
      ${models}
      union Pet extends PetBase { cat: Cat, dog: Dog }
      @post op send(@body pet: Pet): Pet;
    `,
    {},
    UnionExtendsEmitterTester,
  );

  expectDiagnostics(diagnostics, [
    { code: "@azure-tools/typespec-azure-core/union-enums-invalid-kind", severity: "warning" },
    { code: "@azure-tools/typespec-azure-core/union-enums-invalid-kind", severity: "warning" },
  ]);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      type: "combined",
      name: "Pet",
      types: [expect.objectContaining({ name: "Cat" }), expect.objectContaining({ name: "Dog" })],
    }),
  );
  expect(codeModel.types.find((type) => type.name === "PetBase")).not.toHaveProperty(
    "isDiscriminatedUnionBase",
  );
});

it.each([
  [
    "inherited",
    "model Cat extends PetBase { meow: boolean; } model Dog extends PetBase { bark: boolean; }",
    [],
  ],
  [
    "structurally compatible",
    "model Cat { name: string; meow: boolean; } model Dog { name: string; bark: boolean; }",
    [
      { code: "@azure-tools/typespec-azure-core/union-enums-invalid-kind", severity: "warning" },
      { code: "@azure-tools/typespec-azure-core/union-enums-invalid-kind", severity: "warning" },
    ],
  ],
])(
  "treats a discriminated constrained union with %s variants as a discriminator",
  async (_, models, expectedDiagnostics) => {
    const { codeModel, diagnostics } = await emitCodeModel(
      `
      import "@typespec/http";
      using TypeSpec.Http;

      @service namespace Test;
      model PetBase { name: string; }
      ${models}
      @discriminated(#{ envelope: "none", discriminatorPropertyName: "petType" })
      union Pet extends PetBase { feline: Cat, canine: Dog }
      @post op send(@body pet: Pet): Pet;
    `,
      {},
      UnionExtendsEmitterTester,
    );

    expectDiagnostics(diagnostics, expectedDiagnostics);
    expect(codeModel.types).toContainEqual(
      expect.objectContaining({
        type: "model",
        name: "PetBase",
        isDiscriminatedUnionBase: true,
        properties: expect.arrayContaining([
          expect.objectContaining({ wireName: "petType", isDiscriminator: true }),
        ]),
        discriminatedSubtypes: {
          feline: expect.objectContaining({ name: "Cat" }),
          canine: expect.objectContaining({ name: "Dog" }),
        },
      }),
    );
    expect(codeModel.types).not.toContainEqual(
      expect.objectContaining({ type: "combined", name: "Pet" }),
    );
    for (const [name, value] of [
      ["Cat", "feline"],
      ["Dog", "canine"],
    ]) {
      expect(codeModel.types).toContainEqual(
        expect.objectContaining({
          name,
          isDiscriminatedUnionVariant: true,
          discriminatorValue: value,
          parents: expect.arrayContaining([expect.objectContaining({ name: "PetBase" })]),
        }),
      );
    }
  },
);

it("keeps cross-namespace structural variants available for discriminated inputs", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;

      @service namespace Test;
      namespace Animals { model PetBase { name: string; } }
      namespace Kinds {
        model Cat { name: string; meow: boolean; }
        model Dog { name: string; bark: boolean; }
      }
      @discriminated(#{ envelope: "none" })
      union Pet extends Animals.PetBase { cat: Kinds.Cat, dog: Kinds.Dog }
      @post op send(@body pet: Pet): Pet;
    `,
    {},
    UnionExtendsEmitterTester,
  );

  expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "PetBase",
      isDiscriminatedUnionBase: true,
      clientNamespace: "test.animals",
      discriminatedSubtypes: expect.objectContaining({
        cat: expect.objectContaining({
          name: "Cat",
          clientNamespace: "test.kinds",
          isDiscriminatedUnionVariant: true,
        }),
        dog: expect.objectContaining({
          name: "Dog",
          clientNamespace: "test.kinds",
          isDiscriminatedUnionVariant: true,
        }),
      }),
    }),
  );
});

it("preserves enum discriminator values on structurally compatible variants", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;

      @service namespace Test;
      union PetKind { cat: "cat", dog: "dog" }
      model PetBase { kind: PetKind; name: string; }
      model Cat { kind: "cat"; name: string; meow: boolean; }
      model Dog { kind: "dog"; name: string; bark: boolean; }
      @discriminated(#{ envelope: "none" })
      union Pet extends PetBase { cat: Cat, dog: Dog }
      @post op send(@body pet: Pet): Pet;
    `,
    {},
    UnionExtendsEmitterTester,
  );

  expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
  for (const [name, value] of [
    ["Cat", "cat"],
    ["Dog", "dog"],
  ]) {
    expect(codeModel.types).toContainEqual(
      expect.objectContaining({
        name,
        properties: expect.arrayContaining([
          expect.objectContaining({
            wireName: "kind",
            isDiscriminator: true,
            type: expect.objectContaining({ type: "enumvalue", value }),
          }),
        ]),
      }),
    );
  }
});

it("preserves recursive references in structurally compatible discriminated unions", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;

      @service namespace Test;
      model PetBase { name: string; friend?: Pet; }
      model Cat { name: string; friend?: Pet; meow: boolean; }
      model Dog { name: string; friend?: Pet; bark: boolean; }
      @discriminated(#{ envelope: "none" })
      union Pet extends PetBase { cat: Cat, dog: Dog }
      @post op send(@body pet: Pet): Pet;
    `,
    {},
    UnionExtendsEmitterTester,
  );

  expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "PetBase",
      properties: expect.arrayContaining([
        expect.objectContaining({
          wireName: "friend",
          type: expect.objectContaining({ type: "model", name: "PetBase" }),
        }),
      ]),
      discriminatedSubtypes: expect.objectContaining({
        cat: expect.objectContaining({ name: "Cat" }),
        dog: expect.objectContaining({ name: "Dog" }),
      }),
    }),
  );
});

it.each(["PetBase", "Cat"])(
  "does not duplicate a discriminator when a recursive %s is emitted first",
  async (firstModel) => {
    const { codeModel, diagnostics } = await emitCodeModel(
      `
        import "@typespec/http";
        import "@azure-tools/typespec-client-generator-core";
        using TypeSpec.Http;
        using Azure.ClientGenerator.Core;

        @service namespace Test;
        union PetKind { cat: "cat", dog: "dog" }
        model PetBase { friend?: Pet; @clientName("pet_kind") kind: PetKind; name: string; }
        model Cat { friend?: Pet; kind: "cat"; name: string; meow: boolean; }
        model Dog { friend?: Pet; kind: "dog"; name: string; bark: boolean; }
        @discriminated(#{ envelope: "none" })
        union Pet extends PetBase { cat: Cat, dog: Dog }
        @get @route("/first") op first(): ${firstModel};
        @post @route("/pet") op send(@body pet: Pet): Pet;
      `,
      {},
      UnionExtendsEmitterTester,
    );

    expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
    for (const name of ["Pet", "CatForPet", "DogForPet"]) {
      const model = codeModel.types.find((type) => type.name === name);
      const discriminators = model?.properties?.filter((property) => property.wireName === "kind");
      expect(discriminators).toHaveLength(1);
      expect(discriminators?.[0]).toMatchObject({ isDiscriminator: true });
    }
    const baseKind = codeModel.types
      .find((type) => type.name === "Pet")
      ?.properties?.find((property) => property.wireName === "kind");
    expect(baseKind).toMatchObject({
      clientName: "pet_kind",
      isPolymorphic: true,
      type: { type: "enum", name: "PetKind" },
    });
    for (const [name, tag] of [
      ["CatForPet", "cat"],
      ["DogForPet", "dog"],
    ]) {
      const variantKind = codeModel.types
        .find((type) => type.name === name)
        ?.properties?.find((property) => property.wireName === "kind");
      expect(variantKind).toMatchObject({ type: { type: "enumvalue", value: tag } });
    }
  },
);

it("preserves an inherited discriminator's client name for a structural union", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      import "@azure-tools/typespec-client-generator-core";
      using TypeSpec.Http;
      using Azure.ClientGenerator.Core;

      @service namespace Test;
      model Tagged { @clientName("animal_kind") kind: string; }
      model Common extends Tagged { name: string; }
      model PetBase extends Common {}
      model Cat { kind: "cat"; name: string; meow: boolean; }
      @discriminated(#{ envelope: "none" })
      union Pet extends PetBase { cat: Cat }
      @post op send(@body pet: Pet): Pet;
    `,
    {},
    UnionExtendsEmitterTester,
  );

  expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "PetBase",
      properties: expect.arrayContaining([
        expect.objectContaining({
          wireName: "kind",
          clientName: "animal_kind",
          isDiscriminator: true,
        }),
      ]),
    }),
  );
});

it("reports structural variants shared between incompatible discriminated bases", async () => {
  const [, diagnostics] = await UnionExtendsEmitterTester.compileAndDiagnose(
    `
      import "@typespec/http";
      using TypeSpec.Http;

      @service namespace Test;
      model Base1 { name: string; }
      model Base2 { name: string; }
      model Cat { name: string; meow: boolean; }
      model Dog { name: string; bark: boolean; }
      model Fish { name: string; swim: boolean; }
      @discriminated(#{ envelope: "none" }) union Pet1 extends Base1 { cat: Cat, dog: Dog }
      @discriminated(#{ envelope: "none" }) union Pet2 extends Base2 { cat: Cat, fish: Fish }
      @post op send(@body pet: Pet1): Pet2;
    `,
    {
      compilerOptions: {
        options: {
          "@typespec/http-client-python": { "emit-yaml-only": true },
        },
      },
    },
  );

  expectDiagnostics(
    diagnostics.filter((diagnostic) => diagnostic.severity === "error"),
    {
      code: "@typespec/http-client-python/discriminated-union-model-conflict",
      message: /a variant is already used by a discriminated union with another base/,
    },
  );
});

it("reports a conflicting discriminated union only once when it is referenced repeatedly", async () => {
  const [, diagnostics] = await UnionExtendsEmitterTester.compileAndDiagnose(
    `
      import "@typespec/http";
      using TypeSpec.Http;

      @service namespace Test;
      model Base1 { name: string; }
      model Base2 { name: string; }
      model Cat { name: string; meow: boolean; }
      model Dog { name: string; bark: boolean; }
      model Fish { name: string; swim: boolean; }
      @discriminated(#{ envelope: "none" }) union Pet1 extends Base1 { cat: Cat, dog: Dog }
      @discriminated(#{ envelope: "none" }) union Pet2 extends Base2 { cat: Cat, fish: Fish }
      @route("/first") @post op first(@body pet: Pet1): Pet1;
      @route("/second") @post op second(@body pet: Pet2): Pet2;
      @route("/third") @post op third(@body pet: Pet2): Pet2;
    `,
    {
      compilerOptions: {
        options: {
          "@typespec/http-client-python": { "emit-yaml-only": true },
        },
      },
    },
  );

  expectDiagnostics(
    diagnostics.filter((diagnostic) => diagnostic.severity === "error"),
    {
      code: "@typespec/http-client-python/discriminated-union-model-conflict",
      message: /a variant is already used by a discriminated union with another base/,
    },
  );
});

it.each([
  [
    "structural",
    "model Cat { name: string; meow: boolean; } model Dog { name: string; bark: boolean; }",
  ],
  [
    "nominal",
    "model Cat extends PetBase { meow: boolean; } model Dog extends PetBase { bark: boolean; }",
  ],
])(
  "keeps different discriminated unions over the same base separate with %s variants",
  async (_, models) => {
    const { codeModel, diagnostics } = await emitCodeModel(
      `
      import "@typespec/http";
      using TypeSpec.Http;
      @service namespace Test;
      model PetBase { name: string; }
      ${models}
      @discriminated(#{ envelope: "none" }) union Pet extends PetBase { cat: Cat, dog: Dog }
      @discriminated(#{ envelope: "none" }) union CatOnly extends PetBase { cat: Cat }
      @route("/pets") @post op pets(@body pet: Pet): Pet;
      @route("/cats") @post op cats(@body cat: CatOnly): CatOnly;
    `,
      {},
      UnionExtendsEmitterTester,
    );
    expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
    expect(codeModel.types).toContainEqual(
      expect.objectContaining({
        name: "Pet",
        discriminatedSubtypes: {
          cat: expect.objectContaining({ name: "CatForPet" }),
          dog: expect.objectContaining({ name: "DogForPet" }),
        },
      }),
    );
    expect(codeModel.types).toContainEqual(
      expect.objectContaining({
        name: "CatOnly",
        discriminatedSubtypes: { cat: expect.objectContaining({ name: "CatForCatOnly" }) },
      }),
    );
  },
);

it("does not inject a union discriminator into a model used directly", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;
      @service namespace Test;
      model PetBase { name: string; }
      model Cat { name: string; meow: boolean; }
      model Dog { name: string; bark: boolean; }
      @discriminated(#{ envelope: "none" }) union Pet extends PetBase { cat: Cat, dog: Dog }
      @route("/pets") @post op pets(@body pet: Pet): Pet;
      @route("/cats") @post op cats(@body cat: Cat): Cat;
    `,
    {},
    UnionExtendsEmitterTester,
  );
  expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "Cat",
      parents: [],
      properties: expect.not.arrayContaining([expect.objectContaining({ wireName: "kind" })]),
    }),
  );
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "Pet",
      discriminatedSubtypes: expect.objectContaining({
        cat: expect.objectContaining({ name: "CatForPet" }),
      }),
    }),
  );
});

it.each([
  ["structural", "model Cat { name: string; meow: boolean; }"],
  ["nominal", "model Cat extends PetBase { meow: boolean; }"],
])("preserves an independently used subclass of a %s union variant", async (_, cat) => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;
      @service namespace Test;
      model PetBase { name: string; }
      ${cat}
      model Kitten extends Cat { age: int32; }
      @discriminated(#{ envelope: "none" }) union Pet extends PetBase { cat: Cat }
      @route("/pets") @post op pets(@body pet: Pet): Pet;
      @route("/kittens") @post op kittens(@body kittens: Kitten[]): Kitten[];
    `,
    {},
    UnionExtendsEmitterTester,
  );
  expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "Cat",
      properties: expect.not.arrayContaining([expect.objectContaining({ wireName: "kind" })]),
    }),
  );
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "Pet",
      discriminatedSubtypes: { cat: expect.objectContaining({ name: "CatForPet" }) },
    }),
  );
});

it("preserves standalone models in a model-only package", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@azure-tools/typespec-client-generator-core";
      using Azure.ClientGenerator.Core;
      #suppress "@typespec/http-client-python/no-sdk-clients" "This package has models only."
      @access(Access.public) @usage(Usage.input | Usage.output) @clientNamespace("Models")
      model Container { pet: Pet; }
      model PetBase { name: string; }
      model Cat { name: string; meow: boolean; }
      @discriminated(#{ envelope: "none" }) union Pet extends PetBase { cat: Cat }
    `,
    {},
    UnionExtendsEmitterTester,
  );
  expect(diagnostics.filter((diagnostic) => diagnostic.severity === "error")).toEqual([]);
  expect(codeModel.clients).toHaveLength(0);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "Cat",
      properties: expect.not.arrayContaining([expect.objectContaining({ wireName: "kind" })]),
    }),
  );
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      name: "Pet",
      discriminatedSubtypes: { cat: expect.objectContaining({ name: "CatForPet" }) },
    }),
  );
});

it("does not mark an ordinary discriminator model as a discriminated union", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@typespec/http";
    using TypeSpec.Http;

    @service namespace Test;
    @discriminator("kind") model PetBase { kind: string; name: string; }
    model Cat extends PetBase { kind: "cat"; meow: boolean; }
    @post op send(@body pet: PetBase): PetBase;
  `);

  expectDiagnostics(diagnostics, []);
  expect(codeModel.types.find((type) => type.name === "PetBase")).not.toHaveProperty(
    "isDiscriminatedUnionBase",
  );
});
