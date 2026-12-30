import { deepStrictEqual, strictEqual, throws } from "assert";
import { describe, it } from "vitest";
import type { TypeNameOptions } from "../../src/index.js";
import { getEntityName, getTypeName } from "../../src/index.js";
import { Tester } from "../tester.js";

async function getNameFor(code: string, options: TypeNameOptions = {}) {
  const { target } = (await Tester.compile(code)) as any;
  return getTypeName(target, options);
}

async function assertNameFor(code: string, name: string, options: TypeNameOptions = {}) {
  strictEqual(await getNameFor(code, options), name);
}

describe("Namespaces", () => {
  it("single namespace returned as its name", () =>
    assertNameFor(`namespace /*target*/Foo {}`, "Foo"));
  it("join namespace and subnamespaces", () =>
    assertNameFor(`namespace Foo./*target*/Bar {}`, "Foo.Bar"));
  it("keeps TypeSpec as top level namespace", () =>
    assertNameFor(`namespace TypeSpec.Foo./*target*/Bar {}`, "TypeSpec.Foo.Bar"));
  it("keeps TypeSpec as bottom level namespace", () =>
    assertNameFor(`namespace Foo.Bar./*target*/TypeSpec {}`, "Foo.Bar.TypeSpec"));
  it("filter out some namespace with callback", () =>
    assertNameFor(`namespace Foo.Bar./*target*/Baz {}`, "Baz", {
      namespaceFilter: (ns) => ns.name !== "Bar",
    }));
});

describe("scalar", () => {
  it("simple scalar", () => assertNameFor(`scalar /*target*/unreal;`, "unreal"));
  it("include namespace qualifier", () =>
    assertNameFor(`namespace Foo { scalar /*target*/unreal; }`, "Foo.unreal"));
  it("keeps TypeSpec as top level namespace", () =>
    assertNameFor(`namespace TypeSpec.Foo { scalar /*target*/unreal; }`, "TypeSpec.Foo.unreal"));
  it("keeps TypeSpec as bottom level namespace", () =>
    assertNameFor(`namespace Foo.TypeSpec { scalar /*target*/unreal; }`, "Foo.TypeSpec.unreal"));
});

describe("union", () => {
  it("simple named union", () => assertNameFor(`union /*target*/Pet {}`, "Pet"));
  it("include namespace qualifier", () =>
    assertNameFor(`namespace Foo { union /*target*/Pet {} }`, "Foo.Pet"));
});

describe("recursive model expression", () => {
  async function assertPropertyTypeName(code: string, name: string) {
    const { target } = (await Tester.compile(code)) as any;
    strictEqual(getTypeName(target.type), name);
  }

  it("elides a reference back to the enclosing expression", () =>
    assertPropertyTypeName(
      `model Test { /*target*/nested: { b: string; parent?: Test.nested::type } }`,
      "{ b: string, parent: { ... } }",
    ));

  it("elides a reference going through an array and a union", () =>
    assertPropertyTypeName(
      `model Test { /*target*/nested: { parents: Test.nested::type[] | null } }`,
      "{ parents: { ... }[] | null }",
    ));

  it("keeps the full name of an expression repeated without recursion", () =>
    assertPropertyTypeName(
      `
      alias Shared = { a: string };
      model Test { /*target*/nested: { one: Shared, two: Shared } }`,
      "{ one: { a: string }, two: { a: string } }",
    ));

  it("elides a reference going through a function type", () =>
    assertPropertyTypeName(
      `model Test { /*target*/nested: { f: fn(x: Test.nested::type) => void } }`,
      "{ f: fn (x: { ... }) => void }",
    ));

  it("elides a reference going through a function return type", () =>
    assertPropertyTypeName(
      `model Test { /*target*/nested: { f: fn() => Test.nested::type } }`,
      "{ f: fn () => { ... } }",
    ));

  it("doesn't affect separate calls made from the namespace filter", async () => {
    const { target } = (await Tester.compile(`
      namespace Foo { model Child {} }
      model Test { /*target*/nested: { p: Foo.Child } }
    `)) as any;
    const namesInFilter: string[] = [];
    const name = getTypeName(target.type, {
      namespaceFilter: () => {
        namesInFilter.push(getTypeName(target.type));
        return true;
      },
    });
    strictEqual(name, "{ p: Foo.Child }");
    deepStrictEqual(namesInFilter, ["{ p: Foo.Child }"]);
  });

  it("prints the full name again after a filter threw", async () => {
    const { target } = (await Tester.compile(`
      namespace Foo { model Child {} }
      model Test { /*target*/nested: { p: Foo.Child } }
    `)) as any;
    throws(() =>
      getTypeName(target.type, {
        namespaceFilter: () => {
          throw new Error("filter failed");
        },
      }),
    );
    strictEqual(getTypeName(target.type), "{ p: Foo.Child }");
  });
});

describe("options apply to nested names", () => {
  const code = `
    namespace Foo {
      model Bar {}
      enum Kind { a }
    }
  `;

  it("function type parameters and return type", async () => {
    const { target } = (await Tester.compile(`
      ${code}
      model Test { /*target*/prop: fn(x: Foo.Bar) => Foo.Bar }
    `)) as any;
    strictEqual(getTypeName(target.type), "fn (x: Foo.Bar) => Foo.Bar");
    strictEqual(getTypeName(target.type, { nameOnly: true }), "fn (x: Bar) => Bar");
  });

  it("type or value constraint", async () => {
    const { target } = (await Tester.compile(`
      ${code}
      model Test { /*target*/prop: fn(x: Foo.Bar | valueof Foo.Kind) => void }
    `)) as any;
    strictEqual(getTypeName(target.type), "fn (x: Foo.Bar | valueof Foo.Kind) => void");
    strictEqual(getTypeName(target.type, { nameOnly: true }), "fn (x: Bar | valueof Kind) => void");
  });

  it("enum value", async () => {
    const { target } = (await Tester.compile(`
      ${code}
      model Test { /*target*/prop: Foo.Kind = Foo.Kind.a }
    `)) as any;
    strictEqual(getEntityName(target.defaultValue), "Foo.Kind.a");
    strictEqual(getEntityName(target.defaultValue, { nameOnly: true }), "Kind.a");
  });
});

describe("operation parameters", () => {
  it("names a parameter with the operation meta property", async () => {
    const { program } = await Tester.compile(`
      namespace Foo;
      model Bar {}
      op test(param: Bar): void;
    `);
    const [op] = program.resolveTypeReference("Foo.test");
    const param = (op as any).parameters.properties.get("param");
    strictEqual(getTypeName(param), "Foo.test::parameters.param");
  });

  it("includes the interface name", async () => {
    const { program } = await Tester.compile(`
      namespace Foo;
      interface Bar {
        test(param: string): void;
      }
    `);
    const [op] = program.resolveTypeReference("Foo.Bar.test");
    const param = (op as any).parameters.properties.get("param");
    strictEqual(getTypeName(param), "Foo.Bar.test::parameters.param");
  });

  it("respects nameOnly", async () => {
    const { program } = await Tester.compile(`
      namespace Foo;
      op test(param: string): void;
    `);
    const [op] = program.resolveTypeReference("Foo.test");
    const param = (op as any).parameters.properties.get("param");
    strictEqual(getTypeName(param, { nameOnly: true }), "param");
  });
});

describe("Standard library", () => {
  it("omit the TypeSpec qualifier", async () => {
    const { program } = await Tester.compile(``);
    strictEqual(getTypeName(program.resolveTypeReference("TypeSpec.string")[0]!), "string");
  });

  it("omit the TypeSpec.Reflection qualifier", async () => {
    const { program } = await Tester.compile(``);
    strictEqual(
      getTypeName(program.resolveTypeReference("TypeSpec.Reflection.Operation")[0]!),
      "Operation",
    );
  });
});

describe("template parameter access", () => {
  it("returns the stored source path in printable mode", () => {
    const access = {
      kind: "TemplateParameterAccess",
      path: "T.`model`::type.x",
    } as any;

    strictEqual(getTypeName(access), "T.`model`::type.x");
    strictEqual(getTypeName(access, { printable: true }), "T.`model`::type.x");
  });
});
