import { expect, it } from "vitest";
import type { OpenAPI3Schema } from "../../src/types.js";
import { renderTypeSpecForOpenAPI3, validateTsp } from "./utils/tsp-for-openapi3.js";

const schemas: Record<string, OpenAPI3Schema> = {
  Base: {
    type: "object",
    required: ["id"],
    properties: { id: { type: "string" }, name: { type: "string" } },
  },
  Constrained: {
    type: "object",
    properties: {
      id: { type: "string", minLength: 5 },
      size: { type: "object", required: ["x"], properties: { x: { type: "integer" } } },
    },
  },
  Wrapped: {
    anyOf: [{ type: "object", required: ["id"], properties: { id: { type: "string" } } }],
  },
  Derived: { type: "object", allOf: [{ $ref: "#/components/schemas/Base" }] },
};

async function renderProperty(prop: OpenAPI3Schema) {
  const tsp = await renderTypeSpecForOpenAPI3({
    schemas: { ...schemas, Foo: { type: "object", properties: { prop } } },
  });
  await validateTsp(tsp);
  return tsp.slice(tsp.indexOf("model Foo")).replace(/\s+/g, " ").trim();
}

it("keeps the properties next to allOf", async () => {
  const result = await renderProperty({
    type: "object",
    allOf: [{ $ref: "#/components/schemas/Base" }],
    required: ["size"],
    properties: { size: { type: "integer" }, color: { type: "string" } },
  });
  expect(result).toBe("model Foo { prop?: Base & { size: integer; color?: string; }; }");
});

it("keeps the constraints of the properties of an allOf member", async () => {
  const result = await renderProperty({
    allOf: [
      { $ref: "#/components/schemas/Base" },
      { type: "object", properties: { color: { type: "string", minLength: 2 } } },
    ],
  });
  expect(result).toBe("model Foo { prop?: Base & { @minLength(2) color?: string; }; }");
});

it("replaces the properties that are defined again next to a reference", async () => {
  const result = await renderProperty({
    allOf: [
      { $ref: "#/components/schemas/Derived" },
      {
        type: "object",
        required: ["name"],
        properties: { id: { type: "string", enum: ["x"] }, name: { type: "string" } },
      },
    ],
  });
  expect(result).toBe(
    'model Foo { prop?: OmitProperties<Derived, "id" | "name"> & { id: "x"; name: string; }; }',
  );
});

it("keeps the inherited constraints of a property that is defined again", async () => {
  const size: OpenAPI3Schema = { type: "object", properties: { y: { type: "integer" } } };
  const result = await renderProperty({
    allOf: [{ $ref: "#/components/schemas/Constrained" }],
    properties: { id: { type: "string", maxLength: 10 }, size },
  });
  expect(result).toBe(
    'model Foo { prop?: OmitProperties<Constrained, "id" | "size"> & ' +
      "{ @minLength(5) @maxLength(10) id?: string; size?: { x: integer; y?: integer; }; }; }",
  );
});

it("replaces a property of a component that wraps its object in anyOf", async () => {
  const result = await renderProperty({
    allOf: [{ $ref: "#/components/schemas/Wrapped" }],
    properties: { id: { type: "string", enum: ["x"] } },
  });
  expect(result).toBe('model Foo { prop?: OmitProperties<Wrapped, "id"> & { id: "x"; }; }');
});

it("keeps a property named __proto__", async () => {
  const properties = JSON.parse('{ "__proto__": { "type": "string" } }');
  const result = await renderProperty({ allOf: [{ type: "object" }], properties });
  expect(result).toBe("model Foo { prop?: { __proto__?: string; }; }");
});
