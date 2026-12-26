import { expect, it, vi } from "vitest";
import { transformComponentSchemas } from "../../src/cli/actions/convert/transforms/transform-component-schemas.js";
import { createContext } from "../../src/cli/actions/convert/utils/context.js";
import { convertOpenAPI3Document } from "../../src/index.js";
import type {
  OpenAPI3Document,
  OpenAPI3Schema,
  OpenAPISchema3_1,
  Refable,
} from "../../src/types.js";
import { ApiTester } from "../test-host.js";
import { renderTypeSpecForOpenAPI3, validateTsp } from "./utils/tsp-for-openapi3.js";

function documentFor(props: object) {
  return {
    openapi: "3.0.0",
    info: { title: "Test", version: "1.0.0" },
    paths: {},
    ...props,
  } as OpenAPI3Document;
}

async function renderProperty(
  property: Refable<OpenAPI3Schema>,
  schemas: Record<string, OpenAPI3Schema> = {},
) {
  const tsp = await renderTypeSpecForOpenAPI3({
    schemas: { ...schemas, Foo: { type: "object", properties: { prop: property } } },
  });
  await validateTsp(tsp);
  return tsp;
}

it.each([
  ["integer", 0, "prop?: integer = 0;"],
  ["boolean", false, "prop?: boolean = false;"],
  ["string", "", 'prop?: string = "";'],
] as const)("keeps the %s default %j", async (type, value, expected) => {
  expect(await renderProperty({ type, default: value })).toContain(expected);
});

it.each([
  ["date-time", "2020-01-01T00:00:00Z", "utcDateTime"],
  ["date", "2020-01-01", "plainDate"],
  ["time", "10:20:30", "plainTime"],
  ["duration", "PT5M", "duration"],
])("uses a scalar constructor for a %s default", async (format, value, scalar) => {
  const property: OpenAPI3Schema = { type: "string", format, default: value };

  expect(await renderProperty(property)).toContain(
    `prop?: ${scalar} = ${scalar}.fromISO("${value}");`,
  );
  expect(await renderProperty({ type: "array", items: property, default: [value] })).toContain(
    `prop?: ${scalar}[] = #[${scalar}.fromISO("${value}")];`,
  );
});

it("leaves out a bytes default, which has no TypeSpec value", async () => {
  expect(await renderProperty({ type: "string", format: "byte", default: "aGk=" })).toContain(
    "prop?: bytes;",
  );
});

it("escapes interpolation in a string default", async () => {
  expect(await renderProperty({ type: "string", default: "/users/${id}" })).toContain(
    'prop?: string = "/users/\\${id}";',
  );
});

it("uses the enum member for a default next to an allOf reference", async () => {
  const tsp = await renderProperty(
    { allOf: [{ $ref: "#/components/schemas/Color" }], default: "red" },
    { Color: { type: "string", enum: ["red", "blue"] } },
  );
  expect(tsp).toContain("prop?: Color = Color.red;");
});

it("generates valid TypeSpec when a component schema has a default", async () => {
  const schemas = {
    PageSize: { type: "integer", default: 20 },
    Tags: { type: "array", items: { type: "string", default: "a" }, default: ["a"] },
    Counts: { type: "object", additionalProperties: { type: "integer", default: 1 } },
  };
  const document = documentFor({ components: { schemas } });
  const tsp = await convertOpenAPI3Document(document);
  await validateTsp(tsp);
  expect(tsp).toContain("scalar PageSize extends integer;");
  expect(tsp).toContain("model Tags is string[];");
  expect(tsp).toContain("...Record<integer>;");

  const warn = vi.fn();
  const logger: any = { warn };
  transformComponentSchemas(createContext(document, logger), []);
  expect(warn.mock.calls.map(([message]) => message)).toEqual([
    expect.stringContaining('Schema "PageSize" has a default value that will be ignored.'),
    expect.stringContaining('Schema "Tags" has a default value that will be ignored.'),
  ]);
});

it("round-trips defaults of parameters and ignores them on response bodies", async () => {
  const parameters = [
    { name: "skip", in: "query", schema: { type: "integer", default: 0 } },
    {
      name: "since",
      in: "query",
      schema: { type: "string", format: "date", default: "2020-01-01" },
    },
  ];
  const content = { "application/json": { schema: { type: "string", default: "a" } } };
  const responses = { "200": { description: "ok", content } };
  const paths = { "/foo": { get: { operationId: "list", parameters, responses } } };

  const tsp = await convertOpenAPI3Document(documentFor({ paths }));
  const { outputs } = await ApiTester.emit("@typespec/openapi3", {
    "file-type": "json",
  }).compile(tsp);
  const output = JSON.parse(outputs["openapi.json"]);
  expect(output.paths["/foo"].get.parameters).toMatchObject(parameters);
});

it.each<[string, OpenAPISchema3_1]>([
  ["a nullable type", { type: ["string", "null"], default: null }],
  ["a reference to a nullable type", { $ref: "#/components/schemas/Maybe", default: null } as any],
  ["a const", { const: null, default: null }],
])("keeps the null default of %s", async (_, prop) => {
  const Maybe = { type: ["string", "null"] };
  const Foo = { type: "object", properties: { prop } };
  const document = documentFor({ openapi: "3.1.0", components: { schemas: { Maybe, Foo } } });

  const tsp = await convertOpenAPI3Document(document);
  await validateTsp(tsp);
  expect(tsp).toMatch(/prop\?: .*null;/);
  expect(tsp).toContain("= null;");
});

it("leaves out a null default that the type doesn't allow", async () => {
  expect(await renderProperty({ type: "string", default: null as any })).toContain(
    "prop?: string;",
  );
});

it.each([
  ["the same", "a", '@body body: string = "a"'],
  ["another", "b", "@body body: string)"],
])("handles content types with %s default", async (_, xmlDefault, expected) => {
  const content = {
    "application/json": { schema: { type: "string", default: "a" } },
    "application/xml": { schema: { type: "string", default: xmlDefault } },
  };
  const responses = { "204": { description: "No content" } };
  const post = { operationId: "create", requestBody: { required: true, content }, responses };

  const tsp = await convertOpenAPI3Document(documentFor({ paths: { "/foo": { post } } }));
  await validateTsp(tsp);
  expect(tsp.replace(/,?\s+\)/g, ")")).toContain(expected);
});
