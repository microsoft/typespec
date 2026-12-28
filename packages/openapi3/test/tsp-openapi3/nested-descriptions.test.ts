import { expect, it, vi } from "vitest";
import type { OpenAPI3RequestBody, OpenAPI3Schema } from "../../src/types.js";
import {
  type OpenAPI3Options,
  renderTypeSpecForOpenAPI3,
  validateTsp,
} from "./utils/tsp-for-openapi3.js";

async function render(options: OpenAPI3Options) {
  const tsp = await renderTypeSpecForOpenAPI3(options);
  await validateTsp(tsp);
  return tsp;
}

function request(content: OpenAPI3RequestBody["content"], schemas?: OpenAPI3Options["schemas"]) {
  return render({
    schemas,
    paths: {
      "/": {
        post: {
          operationId: "send",
          parameters: [],
          requestBody: { required: true, content },
          responses: { 204: { description: "Done" } },
        },
      },
    },
  });
}

const inline: OpenAPI3Schema = {
  type: "object",
  required: ["bar"],
  properties: { bar: { type: "string", description: "Bar" } },
};
const documentedBar = /\/\*\* Bar \*\/\s+bar: string/;

it("documents each level of an inline object", async () => {
  const tsp = await render({
    schemas: {
      Error: {
        type: "object",
        required: ["foo"],
        properties: {
          foo: {
            ...inline,
            description: "Foo",
            properties: { ...inline.properties, detail: { ...inline, description: "Detail" } },
          },
        },
      },
    },
  });
  expect(tsp).toContain(`model Error {
  /** Foo */
  foo: {
    /** Bar */
    bar: string;

    /** Detail */
    detail?: {
      /** Bar */
      bar: string;
    };
  };
}`);
});

it.each<[string, OpenAPI3Schema]>([
  ["items", { type: "array", items: inline }],
  ["additionalProperties", { type: "object", additionalProperties: inline }],
  ["allOf", { allOf: [inline] }],
  ["allOf with a reference", { allOf: [{ $ref: "#/components/schemas/Base" }, inline] }],
])("documents properties in %s", async (_, value) => {
  const tsp = await render({
    schemas: {
      Base: { type: "object", properties: { id: { type: "string" } } },
      Container: { type: "object", properties: { value } },
    },
  });
  expect(tsp).toMatch(documentedBar);
});

it.each(["oneOf", "anyOf"])("documents named and inline %s members", async (keyword) => {
  const choice = { [keyword]: [inline, { type: "string" }] };
  const tsp = await render({
    schemas: { Choice: choice, Container: { type: "object", properties: { value: choice } } },
  });
  expect(tsp.match(new RegExp(documentedBar, "g"))).toHaveLength(2);
});

it("keeps descriptions beside references and decorators", async () => {
  const tsp = await render({
    schemas: {
      Item: inline,
      Container: {
        type: "object",
        properties: {
          data: {
            type: "object",
            properties: {
              item: { $ref: "#/components/schemas/Item", description: "Reference" },
              tag: { type: "string", minLength: 1, description: "Tag" },
            },
          },
        },
      },
    },
  });
  expect(tsp).toMatch(/\/\*\* Reference \*\/\s+item\?: Item/);
  expect(tsp).toMatch(/\/\*\* Tag \*\/\s+@minLength\(1\)\s+tag\?: string/);
});

it.each([
  ['= | ; : { } ( ) " @ ${name}', '/** = | ; : { } ( ) " \\@ \\${name} */'],
  ["One\rTwo\r\nThree\nFour", "/** * One * Two * Three * Four */"],
  ["before */ after", '@doc("before */ after")'],
  ["before */\nafter", '@doc(""" before */ after """)'],
  ["a `closed` span and ```", "/** a `closed` span and ``` */"],
  ["an open ` span", '@doc("an open ` span")'],
  ["a `span over\ntwo` lines", '@doc(""" a `span over two` lines """)'],
])("formats %j before the property", async (description, docs) => {
  const tsp = await request({
    "application/json": {
      schema: { type: "object", properties: { tag: { type: "string", description } } },
    },
  });
  expect(tsp.replace(/\s+/g, " ")).toContain(`${docs} tag?: string`);
});

it("leaves out a nested description that is not text", async () => {
  const code = { type: "string", description: 404 as unknown as string } as const;
  const tsp = await render({
    schemas: {
      Error: { type: "object", properties: { foo: { type: "object", properties: { code } } } },
    },
  });
  expect(tsp).toMatch(/foo\?: \{\s+code\?: string/);
});

it.each(["operation", "component"])("documents a %s parameter schema", async (place) => {
  const parameter = { in: "query", name: "filter", schema: inline } as const;
  const component = place === "component";
  const tsp = await render({
    parameters: component ? { Filter: parameter } : {},
    paths: {
      "/": {
        get: {
          operationId: "list",
          parameters: [component ? { $ref: "#/components/parameters/Filter" } : parameter],
          responses: { 204: { description: "Done" } },
        },
      },
    },
  });
  expect(tsp).toMatch(documentedBar);
});

it.each(["200", "404", "4XX", "default"])("documents a %s response", async (status) => {
  const response = { description: "Result", content: { "application/json": { schema: inline } } };
  const tsp = await render({
    paths: {
      "/": { get: { operationId: "read", parameters: [], responses: { [status]: response } } },
    },
  });
  expect(tsp).toMatch(documentedBar);
});

it("documents an inline response header schema", async () => {
  const response = { description: "Result", headers: { meta: { schema: inline } } };
  const tsp = await render({
    paths: {
      "/": { get: { operationId: "read", parameters: [], responses: { 200: response } } },
    },
  });
  expect(tsp).toMatch(documentedBar);
});

it.each(["application/json", "application/x-www-form-urlencoded"])(
  "documents a %s body",
  async (mediaType) => {
    expect(await request({ [mediaType]: { schema: inline } })).toMatch(documentedBar);
  },
);

it("uses only the first description for identical body types", async () => {
  const tsp = await request({
    "application/json": { schema: inline },
    "application/x-www-form-urlencoded": {
      schema: { ...inline, properties: { bar: { type: "string", description: "Form bar" } } },
    },
  });
  expect(tsp).toMatch(documentedBar);
  expect(tsp).not.toContain("Form bar");
  expect(tsp.split("@body")[1]).not.toContain("|");
});

it("takes the descriptions of a later body when the first one has none", async () => {
  const tsp = await request({
    "application/json": {
      schema: { ...inline, properties: { bar: { type: "string" } } },
    },
    "application/x-www-form-urlencoded": { schema: inline },
  });
  expect(tsp).toMatch(documentedBar);
  expect(tsp.split("@body")[1]).not.toContain("|");
});

it("keeps inline multipart docs without interpreting defaults or unions in text", async () => {
  const tsp = await request({
    "multipart/form-data": {
      encoding: { meta: { contentType: "application/json" } },
      schema: {
        type: "object",
        properties: {
          meta: {
            type: "object",
            description: "Part",
            properties: {
              bar: { type: "string", description: "a = b | c | null", default: "a | b" },
              note: { type: "string", nullable: true },
            },
          },
        },
      },
    },
  });
  expect(tsp).toMatch(/\/\*\* Part \*\/\s+meta\?: HttpPart</);
  expect(tsp).toMatch(/\/\*\* a = b \| c \| null \*\/\s+bar\?: string = "a \| b"/);
  expect(tsp).toContain('@header contentType: "application/json"');
});

it.each<[string, OpenAPI3Schema, string]>([
  ["array items", { type: "array", items: { type: "string", default: "a" } }, "string[]"],
  ...(["anyOf", "oneOf"] as const).map((keyword): [string, OpenAPI3Schema, string] => [
    `array items from a member of ${keyword}`,
    {
      type: "array",
      items: { [keyword]: [{ type: "string", default: "a" }, { type: "boolean" }] },
    },
    "(string | boolean)[]",
  ]),
  [
    "additionalProperties",
    { type: "object", additionalProperties: { type: "string", default: "a" } },
    "Record<string>",
  ],
])("leaves out a default of %s", async (_, value, type) => {
  const schema: OpenAPI3Schema = { type: "object", properties: { value } };
  expect(await render({ schemas: { Named: schema } })).toContain(`value?: ${type}`);
  expect(await request({ "application/json": { schema } })).toContain(`value?: ${type}`);
  expect(await request({ "multipart/form-data": { schema } })).toContain(
    `value?: HttpPart<${type}>`,
  );
});

it("leaves out a default beside a reference in a nested union", async () => {
  const mode = { $ref: "#/components/schemas/Mode", default: "a" };
  const items = { anyOf: [{ anyOf: [mode, { type: "boolean" }] }, { type: "integer" }] };
  const tsp = await render({
    schemas: {
      Mode: { type: "string", enum: ["a", "b"] },
      Named: { type: "object", properties: { value: { type: "array", items } } } as OpenAPI3Schema,
    },
  });
  expect(tsp).toContain("value?: (Mode | boolean | integer)[]");
});

it("keeps a required list that two schemas share", async () => {
  const properties: OpenAPI3Schema["properties"] = { a: { type: "string" }, b: { type: "string" } };
  const required = ["a"];
  const tsp = await request({
    "application/json": {
      schema: {
        type: "object",
        properties: {
          first: { type: "object", properties, required },
          second: { allOf: [{ type: "object", properties, required: ["b"] }], required },
        },
      },
    },
  });
  expect(tsp).toContain("b?: string");
});

it("warns once about a multipart part", async () => {
  const warn = vi.spyOn(console, "warn").mockImplementation(() => {});
  const bar: OpenAPI3Schema = { type: "string", readOnly: true, writeOnly: true };
  try {
    await request({
      "multipart/form-data": {
        encoding: { meta: { contentType: "application/json" } },
        schema: {
          type: "object",
          properties: { meta: { type: "object", properties: { bar } } },
        },
      },
    });
    expect(warn).toHaveBeenCalledTimes(1);
  } finally {
    warn.mockRestore();
  }
});

it("leaves out a default of additionalProperties in a named model", async () => {
  const tsp = await render({
    schemas: {
      Bag: { type: "object", additionalProperties: { type: "string", default: "a" } },
    },
  });
  expect(tsp).toContain("...Record<string>;");
});

it.each([undefined, "Bar"])(
  "keeps only inner multipart defaults (docs: %s)",
  async (description) => {
    const tsp = await request(
      { "multipart/form-data": { schema: { $ref: "#/components/schemas/Upload" } } },
      {
        Upload: {
          type: "object",
          properties: {
            meta: {
              type: "object",
              default: { bar: "outer" },
              properties: { bar: { type: "string", default: "inner", description } },
            },
          },
        },
      },
    );
    expect(tsp).toContain("meta?: HttpPart<");
    expect(tsp).toContain('bar?: string = "inner"');
    expect(tsp).not.toContain("outer");
    if (description) expect(tsp).toMatch(/\/\*\* Bar \*\/\s+bar\?: string/);
  },
);
