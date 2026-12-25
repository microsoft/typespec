import { expectDiagnostics, t } from "@typespec/compiler/testing";
import { expect, it } from "vitest";
import {
  EmitterTester,
  UnionExtendsEmitterTester,
  emitCodeModel,
  type CodeModel,
} from "./test-host.js";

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

it("uses TCGC's model conversion for inherited discriminated unions", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;
      @service namespace Test;
      model PetBase { name: string; }
      model Cat extends PetBase { meow: boolean; }
      model Dog extends PetBase { bark: boolean; }
      @discriminated(#{ envelope: "none", discriminatorPropertyName: "petType" })
      union Pet extends PetBase { feline: Cat, canine: Dog }
      @post op send(@body pet: Pet): Pet;
    `,
    {},
    UnionExtendsEmitterTester,
  );

  expectDiagnostics(diagnostics, []);
  expect(codeModel.types).toContainEqual(
    expect.objectContaining({
      type: "model",
      name: "PetBase",
      isDiscriminatedUnionBase: true,
      properties: expect.arrayContaining([
        expect.objectContaining({ wireName: "petType", isDiscriminator: true }),
      ]),
      discriminatedSubtypes: {
        feline: expect.objectContaining({ name: "Cat", discriminatorValue: "feline" }),
        canine: expect.objectContaining({ name: "Dog", discriminatorValue: "canine" }),
      },
    }),
  );
  expect(codeModel.types).not.toContainEqual(
    expect.objectContaining({ type: "combined", name: "Pet" }),
  );
});

it("leaves structural variants as a union when TCGC cannot convert them", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(
    `
      import "@typespec/http";
      using TypeSpec.Http;
      @service namespace Test;
      model PetBase { name: string; }
      model Cat { name: string; meow: boolean; }
      model Dog { name: string; bark: boolean; }
      @discriminated(#{ envelope: "none" })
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

/** Collect every operation's `bodyParameter` in the emitted code model, keyed by operation name. */
function bodyParametersByOperation(codeModel: CodeModel): Record<string, Record<string, unknown>> {
  const result: Record<string, Record<string, unknown>> = {};
  const visit = (node: unknown): void => {
    if (Array.isArray(node)) {
      node.forEach(visit);
    } else if (node && typeof node === "object") {
      const record = node as Record<string, unknown>;
      if (typeof record.name === "string" && record.bodyParameter) {
        result[record.name] = record.bodyParameter as Record<string, unknown>;
      }
      Object.values(record).forEach(visit);
    }
  };
  visit(codeModel.clients);
  return result;
}

it("keeps the REST name as the body wire name when the body is renamed only for the client", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@typespec/http";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Topic {
      title: string;
    }
    @route("/renamed") @put op renamed(@body @clientName("topic") resource: Topic): void;
    @route("/explicit") @put op explicit(@body resource: Topic): void;
    @route("/spread") @put op spread(...Topic): void;
  `);

  expectDiagnostics(diagnostics, []);
  const bodies = bodyParametersByOperation(codeModel);
  // Samples look up REST example values by wire name, so it must stay the REST name.
  expect(bodies["renamed"]).toMatchObject({ clientName: "topic", wireName: "resource" });
  expect(bodies["explicit"]).toMatchObject({ clientName: "resource", wireName: "resource" });
  expect(bodies["spread"]).toMatchObject({ clientName: "body", wireName: "body" });
});
