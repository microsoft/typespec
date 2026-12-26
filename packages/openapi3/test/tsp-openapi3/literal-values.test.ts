import { describe, expect, it } from "vitest";
import { convertOpenAPI3Document } from "../../src/index.js";
import type { OpenAPI3Document } from "../../src/types.js";
import { ApiTester } from "../test-host.js";

async function roundTrip(schema: object): Promise<any> {
  const code = await convertOpenAPI3Document({
    openapi: "3.1.0",
    info: { title: "Test", version: "1.0.0" },
    paths: {},
    components: { schemas: { Foo: schema } },
  } as unknown as OpenAPI3Document);
  const { outputs } = await ApiTester.emit("@typespec/openapi3", {
    "file-type": "json",
    "openapi-versions": ["3.1.0"],
  }).compile(code);
  return JSON.parse(outputs["openapi.json"]).components.schemas.Foo;
}

const values = ["/users/${id}", 'say "hi"', "back\\slash", "tick`tick", "tab\tline\nend", "a b"];

describe("string values with special characters", () => {
  it("round-trips the values of a component enum", async () => {
    const schema = { type: "string", enum: values };
    expect(await roundTrip(schema)).toEqual(schema);
  });

  it("round-trips the values of a nullable component enum", async () => {
    const result = await roundTrip({ type: ["string", "null"], enum: [...values, null] });
    expect(result.anyOf).toEqual([{ type: "string", enum: values }, { type: "null" }]);
  });

  it("round-trips the values of an inline enum", async () => {
    const schema = { type: "object", properties: { prop: { type: "string", enum: values } } };
    expect(await roundTrip(schema)).toEqual(schema);
  });

  it.each(values)("round-trips the const %j", async (value) => {
    const result = await roundTrip({ type: "object", properties: { prop: { const: value } } });
    expect(result.properties.prop).toEqual({ type: "string", enum: [value] });
  });
});
