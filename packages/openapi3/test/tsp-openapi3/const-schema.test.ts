import { strictEqual } from "node:assert";
import { expect, it } from "vitest";
import { convertOpenAPI3Document } from "../../src/index.js";
import { ApiTester } from "../test-host.js";
import { validateTsp } from "./utils/tsp-for-openapi3.js";

it("should convert const schemas to literal types (GitHub Issue #8288)", async () => {
  const tsp = await convertOpenAPI3Document({
    info: {
      title: "Test Service",
      version: "1.0.0",
    },
    openapi: "3.0.0",
    paths: {},
    components: {
      schemas: {
        RealtimeServerEventOutputAudioBufferStarted: {
          type: "object",
          properties: {
            type: {
              "x-stainless-const": true,
              const: "output_audio_buffer.started",
            },
          },
        },
      },
    },
  });

  // The result should contain the literal type, not "unknown"
  strictEqual(tsp.includes('"output_audio_buffer.started"'), true);
  strictEqual(tsp.includes("type: unknown"), false);

  // Also check that the extension is properly handled
  strictEqual(tsp.includes('@extension("x-stainless-const", true)'), true);
});

it.each(["3.1.0", "3.2.0"] as const)(
  "uses const discriminator values to name union variants in OpenAPI %s",
  async (openapi) => {
    const tsp = await convertOpenAPI3Document({
      openapi,
      info: { title: "Test Service", version: "1.0.0" },
      paths: {},
      components: {
        schemas: {
          Cat: {
            type: "object",
            required: ["kind"],
            properties: { kind: { type: "string", const: "cat" } },
          },
          Dog: {
            type: "object",
            required: ["kind"],
            properties: { kind: { type: "string", const: "pet.dog" } },
          },
          Pet: {
            oneOf: [{ $ref: "#/components/schemas/Cat" }, { $ref: "#/components/schemas/Dog" }],
            discriminator: { propertyName: "kind" },
          },
        },
      },
    });

    await validateTsp(tsp);
    expect(tsp).toContain("cat: Cat,");
    expect(tsp).toContain("`pet.dog`: Dog,");
  },
);

it("keeps an empty const variant distinct from the unnamed fallback", async () => {
  const tsp = await convertOpenAPI3Document({
    openapi: "3.1.0",
    info: { title: "Test Service", version: "1.0.0" },
    paths: {},
    components: {
      schemas: {
        Empty: {
          type: "object",
          required: ["kind"],
          properties: { kind: { type: "string", const: "" } },
        },
        Fallback: { type: "object", properties: { data: { type: "string" } } },
        Choice: {
          oneOf: [
            { $ref: "#/components/schemas/Empty" },
            { $ref: "#/components/schemas/Fallback" },
          ],
          discriminator: { propertyName: "kind" },
        },
      },
    },
  });

  await validateTsp(tsp);
  expect(tsp).toContain("``: Empty,");
  expect(tsp).toContain("\n  Fallback,");
});

it.each(["Fallback", "#/components/schemas/Fallback"])(
  "round-trips an OpenAPI 3.2 defaultMapping to %s despite its const discriminator",
  async (defaultMapping) => {
    const mapping = { known: "#/components/schemas/Known" };
    const tsp = await convertOpenAPI3Document({
      openapi: "3.2.0",
      info: { title: "Test Service", version: "1.0.0" },
      paths: {},
      components: {
        schemas: {
          Known: {
            type: "object",
            properties: { data: { type: "string" } },
          },
          Fallback: {
            type: "object",
            required: ["kind"],
            properties: { kind: { type: "string", const: "fallback" } },
          },
          Choice: {
            oneOf: [{ $ref: mapping.known }, { $ref: "#/components/schemas/Fallback" }],
            discriminator: { propertyName: "kind", mapping, defaultMapping },
          },
        },
      },
    });

    const { outputs } = await ApiTester.emit("@typespec/openapi3").compile(tsp, {
      compilerOptions: {
        options: {
          "@typespec/openapi3": { "openapi-versions": ["3.2.0"], "output-file": "openapi.json" },
        },
      },
    });
    expect(JSON.parse(outputs["openapi.json"]).components.schemas.Choice.discriminator).toEqual({
      propertyName: "kind",
      mapping,
      defaultMapping: "#/components/schemas/Fallback",
    });
  },
);
