import { expect, it } from "vitest";
import { convertOpenAPI3Document } from "../../src/index.js";
import type { OpenAPI3Document, OpenAPI3Schema } from "../../src/types.js";
import { ApiTester } from "../test-host.js";

const Base: OpenAPI3Schema = {
  type: "object",
  required: ["id"],
  properties: { id: { type: "string" } },
};

async function roundTrip(schema: OpenAPI3Schema) {
  const document: OpenAPI3Document = {
    openapi: "3.0.0",
    info: { title: "Test", version: "1.0.0" },
    paths: {},
    components: { schemas: { Base, Foo: schema } },
  };
  const code = await convertOpenAPI3Document(document);
  const { outputs } = await ApiTester.emit("@typespec/openapi3", {
    "file-type": "json",
  }).compile(code);
  return JSON.parse(outputs["openapi.json"]).components.schemas.Foo;
}

it.each<[string, OpenAPI3Schema]>([
  [
    "properties",
    {
      type: "object",
      nullable: true,
      required: ["street"],
      properties: { street: { type: "string", minLength: 1 }, zip: { type: "string" } },
    },
  ],
  [
    "additionalProperties",
    { type: "object", nullable: true, additionalProperties: { type: "string" } },
  ],
  ["allOf", { type: "object", nullable: true, allOf: [{ $ref: "#/components/schemas/Base" }] }],
])("keeps the %s of a nullable component schema", async (_, schema) => {
  expect(await roundTrip(schema)).toEqual(schema);
});

it("keeps the properties next to the allOf of a nullable component schema", async () => {
  const street: OpenAPI3Schema = { type: "string", minLength: 1 };
  const result = await roundTrip({
    type: "object",
    nullable: true,
    allOf: [{ $ref: "#/components/schemas/Base" }],
    required: ["street"],
    properties: { street },
  });
  expect(result).toEqual({
    type: "object",
    nullable: true,
    required: ["id", "street"],
    properties: { ...Base.properties, street },
  });
});

it("ignores the default value of a nullable component schema", async () => {
  const schema: OpenAPI3Schema = {
    type: "object",
    nullable: true,
    properties: { a: { type: "string" } },
  };
  expect(await roundTrip({ ...schema, default: { a: "b" } })).toEqual(schema);
});
