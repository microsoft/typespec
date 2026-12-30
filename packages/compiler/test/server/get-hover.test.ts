import { deepStrictEqual, ok, strictEqual } from "assert";
import { describe, it } from "vitest";
import type { Hover } from "vscode-languageserver";
import { MarkupKind } from "vscode-languageserver";
import { extractCursor } from "../../src/testing/source-utils.js";
import { createTestServerHost } from "../../src/testing/test-server-host.js";

describe("scalar", () => {
  it("scalar declaration", async () => {
    const hover = await getHoverAtCursor(
      `
          scalar myStr┆ing;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "scalar myString\n" + "```",
      },
    });
  });

  it("scalar reference", async () => {
    const hover = await getHoverAtCursor(
      `
          scalar myString;
          scalar myStringEx extends myStr┆ing;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "scalar myString\n" + "```",
      },
    });
  });

  it("scalar init with object literal argument", async () => {
    const hover = await getHoverAtCursor(`          
      model MyModel {
        /**
         * name of the model
         */
        name: string;
      }
      scalar MyString extends string{
        init createFromModel(arg: MyModel);
      }
      const abc = MyString.createFromModel(#{ na┆me: "hello" });
      `);
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "(model property)\n```typespec\nMyModel.name: string\n```\n\nname of the model",
      },
    });
  });
});

describe("enum", () => {
  it("normal enum", async () => {
    const hover = await getHoverAtCursor(
      `
        enum Direc┆tion {
          North,
          East,
          South,
          West,
        }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "enum Direction\n" + "```",
      },
    });
  });

  it("normal enum member in namespace", async () => {
    const hover = await getHoverAtCursor(
      `
        namespace TestNS;
        enum Direction {
          Nor┆th,
          East,
          South,
          West,
        }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "(enum member)\n" + "```typespec\n" + "TestNS.Direction.North\n" + "```",
      },
    });
  });
});

describe("alias", () => {
  it("test alias declaration", async () => {
    const hover = await getHoverAtCursor(
      `
          namespace TestNS;
          alias Mix┆ed<T> = string | int16 | Array<T>;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "alias TestNS.Mixed<T>\n" + "```",
      },
    });
  });

  it("test alias reference", async () => {
    const hover = await getHoverAtCursor(
      `
          namespace TestNS;
          alias myString = string;
          alias myStringEx = myStr┆ing;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "alias TestNS.myString\n" + "```",
      },
    });
  });
});

describe("decorator", () => {
  it("test decorator", async () => {
    const hover = await getHoverAtCursor(
      `
          import "./dec-types.js";

          /**
           * description of single decorator
           */
          extern dec single(context);

          @si┆ngle
          namespace TestNS;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value:
          "```typespec\n" +
          "dec single(context: unknown)\n" +
          "```\n\n" +
          "description of single decorator",
      },
    });
  });

  const decArgModelDef = `
    import "./dec-types.js";

    /**
     * my log context
     */
    model MyLogContext<T> {
      /**
       * name of log context 
       */
      name: string;
      /**
       * items of context
       */
      item: Record<T>;
    }

    /**
     * my log argument
     */
    model MyLogArg{
      /**
       * my log message
       */
      msg: string;
      /**
       * my log id
       */
      id: int16;
      /**
       * my log context
       */
      context: MyLogContext<string>;
    }

    extern dec single(target, arg: MyLogArg);`;

  it("test model expression as decorator parameter value", async () => {
    const hover = await getHoverAtCursor(
      `
          ${decArgModelDef}
          @single({
            ms┆g: "hello",
            id: 1,
            context: {
              name: "my context",
              item: {
                key: "value"
              }
            }
          
          })
          namespace TestNS;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value:
          "(model property)\n" +
          "```typespec\n" +
          "MyLogArg.msg: string\n" +
          "```\n" +
          "\n" +
          "my log message",
      },
    });
  });

  it("test nested model expression as decorator parameter value", async () => {
    const hover = await getHoverAtCursor(
      `
          ${decArgModelDef}
          @single({
            msg: "hello",
            id: 1,
            context: {
              name: "my context",
              it┆em: {
                key: "value"
              }
            }
          
          })
          namespace TestNS;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value:
          "(model property)\n" +
          "```typespec\n" +
          "MyLogContext<T>.item: Record<Element>\n" +
          "```\n" +
          "\n" +
          "items of context",
      },
    });
  });
});

describe("namespace", () => {
  it("normal namespace", async () => {
    const hover = await getHoverAtCursor(
      `
          namespace Test┆NS;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "namespace TestNS\n" + "```",
      },
    });
  });

  it("nested namespace", async () => {
    const hover = await getHoverAtCursor(
      `
        namespace Foo {
          namespace Bar {
            namespace B┆az {
              model SampleModel {}
            }
          }
        }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "namespace Foo.Bar.Baz\n" + "```",
      },
    });
  });
});

describe("model", () => {
  it("model declaration", async () => {
    const hover = await getHoverAtCursor(
      `
          model Ani┆mal{
              name: string;
              age: int16;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "model Animal\n" + "```",
      },
    });
  });

  it("model property with function type", async () => {
    const hover = await getHoverAtCursor(`
        model Test {
          fu┆nc: fn(v: valueof string) => valueof string;
        }
      `);

    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value:
          "(model property)\n```typespec\nTest.func: fn (v: valueof string) => valueof string\n```",
      },
    });
  });

  it("model reference", async () => {
    const hover = await getHoverAtCursor(
      `
          model Animal{
            name: string;
            age: int16;
          }
          model Cat is Ani┆mal{
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "model Animal\n" + "```",
      },
    });
  });

  it("model in namespace", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          model Ani┆mal{
              name: string;
              age: int16;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "model TestNs.Animal\n" + "```",
      },
    });
  });

  it("model with one template arg", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          model Ani┆mal<T>{
              name: string;
              age: int16;
              tTag: T;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "model TestNs.Animal<T>\n" + "```",
      },
    });
  });

  it("model with two template args", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          model Ani┆mal<T, P>{
              name: string;
              age: int16;
              tTag: T;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "model TestNs.Animal<T, P>\n" + "```",
      },
    });
  });

  it("model with extends and is (full definition expected)", async () => {
    const hover = await getHoverAtCursor(
      `
          namespace TestNs;
          
          model Do┆g is Animal<string, DogProperties> {
              barkVolume: int32;
          }

          model Animal<T, P> extends AnimalBase<P>{
              name: string;
              age: int16;
              tTag: T;
          }

          model AnimalBase<P> {
              id: string;
              properties: P;
          }


          model DogProperties {
              breed: string;
              color: string;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: `\`\`\`typespec
model TestNs.Dog
\`\`\`

*Full Definition:*

\`\`\`typespec
model TestNs.Dog{
  name: string;
  age: int16;
  tTag: string;
  barkVolume: int32;
  id: string;
  properties: TestNs.DogProperties;
}
\`\`\``,
      },
    });
  });
});

describe("interface", () => {
  it("interface declaration", async () => {
    const hover = await getHoverAtCursor(
      `
          interface IAct┆ions{
              fly(): void;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "interface IActions\n" + "```",
      },
    });
  });

  it("interface reference", async () => {
    const hover = await getHoverAtCursor(
      `
          interface IActions{
              fly(): void;
          }
          interface IActionsEx extends IAct┆ions{
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "interface IActions\n" + "```",
      },
    });
  });

  it("interface in namespace", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          interface IAct┆ions{
            fly(): void;
        }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "interface TestNs.IActions\n" + "```",
      },
    });
  });

  it("interface with extends", async () => {
    const hover = await getHoverAtCursor(
      `
          namespace TestNs;
          
          interface IActions{
            fly(): void;
          }

          interface Bi┆rd extends IActions {
            eat(): void;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: `\`\`\`typespec
interface TestNs.Bird
\`\`\`

*Full Definition:*

\`\`\`typespec
interface TestNs.Bird {
  op fly(): void;
  op eat(): void;
}
\`\`\``,
      },
    });
  });
});

describe("operation", () => {
  it("operation declaration", async () => {
    const hover = await getHoverAtCursor(
      `
          op Ea┆t(food: string): void;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "op Eat(food: string): void\n" + "```",
      },
    });
  });

  it("operation reference", async () => {
    const hover = await getHoverAtCursor(
      `
          op Eat(food: string): void;
          op Swallow is Ea┆t;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "op Eat(food: string): void\n" + "```",
      },
    });
  });

  it("operation in namespace", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          op Ea┆t(food: string): void;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "op TestNs.Eat(food: string): void\n" + "```",
      },
    });
  });

  it("operation with one template arg", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          op Ea┆t<T>(food: string): void;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "op TestNs.Eat<T>(food: string): void\n" + "```",
      },
    });
  });

  it("operation with two template args", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          op Ea┆t<T, P>(food: string): void;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "op TestNs.Eat<T, P>(food: string): void\n" + "```",
      },
    });
  });

  it("operation in interface", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          interface IActions {
            op Ea┆t<T, P>(food: string): string;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "op TestNs.IActions.Eat<T, P>(food: string): string\n" + "```",
      },
    });
  });

  it("operation in interface with template", async () => {
    const hover = await getHoverAtCursor(
      `
          @service(#{title: "RT"})
          namespace TestNs;
          
          interface IActions<Q> {
            op Ea┆t<T, P>(food: string): string;
          }
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "op TestNs.IActions<Q>.Eat<T, P>(food: string): string\n" + "```",
      },
    });
  });
});

describe("const", () => {
  it("declaration", async () => {
    const hover = await getHoverAtCursor(
      `
          const a┆bc = #{ a: 123 };
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "const abc: { a: 123 }\n" + "```",
      },
    });
  });

  it("reference", async () => {
    const hover = await getHoverAtCursor(
      `
          const abc = #{ a: 123 };
          const def = a┆bc;
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "```typespec\n" + "const abc: { a: 123 }\n" + "```",
      },
    });
  });

  describe("with an invalid value", () => {
    it("shows the declared type on a reference", async () => {
      const hover = await getHoverAtCursor(`
        const abc: { a: string } = #{ a: 123 };
        @example(a┆bc) model Foo { a: string }
      `);
      strictEqual(getHoverValue(hover), "```typespec\nconst abc: { a: string }\n```");
    });

    it("shows the declared type on the declaration", async () => {
      const hover = await getHoverAtCursor(`
        model MyModel { a: string }
        const a┆bc: MyModel = #{ a: 123 };
      `);
      strictEqual(getHoverValue(hover), "```typespec\nconst abc: MyModel\n```");
    });

    it.each([
      ["there is no declared type", "const a┆bc = missing;"],
      ["the declared type is also invalid", "const a┆bc: Missing = 123;"],
    ])("shows an error when %s", async (_, code) => {
      strictEqual(getHoverValue(await getHoverAtCursor(code)), "(error)");
    });

    it.each([
      ["is a value", "const t = 1; const a┆bc: t = missing;"],
      [
        "has an invalid template argument",
        "model Test<T extends string> {} const a┆bc: Test<int32> = 1;",
      ],
    ])("does not report diagnostics again when the declared type %s", async (_, code) => {
      const { source, pos } = extractCursor(code);
      const testHost = await createTestServerHost();
      const textDocument = testHost.addOrUpdateDocument("test.tsp", source);
      const result = await testHost.server.compile(textDocument, undefined, { mode: "core" });
      ok(result);
      const before = [...result.program.diagnostics];
      ok(before.length > 0);

      const position = textDocument.positionAt(pos);
      await testHost.server.getHover({ textDocument, position });
      await testHost.server.getHover({ textDocument, position });
      deepStrictEqual(result.program.diagnostics, before);
    });
  });

  it("object literal property", async () => {
    const hover = await getHoverAtCursor(
      `
          model MyModel {
            /**
             * name of the model
             */
            name: string;
          }
          const abc : MyModel = #{ na┆me: "hello" };
        `,
    );
    deepStrictEqual(hover, {
      contents: {
        kind: MarkupKind.Markdown,
        value: "(model property)\n```typespec\nMyModel.name: string\n```\n\nname of the model",
      },
    });
  });
});

describe("template access", () => {
  it("shows template parameter hover using extends signature", async () => {
    const hover = await getHoverAtCursor(`
        model X<T extends string> {
          value: T┆;
        }
      `);

    const value = getHoverValue(hover);
    ok(value);
    ok(value.includes("(template parameter)"));
    ok(value.includes("T extends string"));
  });

  it("shows template access hover with concrete constraint information", async () => {
    const hover = await getHoverAtCursor(
      `
        model X {
          a: string;
        }
        model Y<M extends X> {
          p: M.a::ty┆pe;
        }
        `,
    );

    const value = getHoverValue(hover);
    ok(value);
    ok(value.includes("(template access)"));
    ok(value.includes("M.a::type extends string"));
  });

  it("shows template access hover for reflection-constrained metaproperties", async () => {
    const hover = await getHoverAtCursor(
      `
        model Y<P extends Reflection.ModelProperty> {
          p: P::ty┆pe;
        }
        `,
    );

    const value = getHoverValue(hover);
    ok(value);
    ok(value.includes("(template access)"));
    ok(value.includes("P::type extends unknown"));
  });

  it("keeps template access hover in template declarations with downstream instantiations", async () => {
    const memberHover = await getHoverAtCursor(`
        model X<s extends Reflection.Scalar> {
          y: s;
        }

        model A<M extends X<string>> {
          z: M.┆y::type;
        }

        op foo<s extends Reflection.Scalar>(): A<X<string>>;

        interface Operations<O extends Reflection.Operation> {
          get(): O::returnType;
        }

        interface Z extends Operations<foo<string>> {}
      `);
    const memberValue = getHoverValue(memberHover);
    ok(memberValue);
    ok(memberValue.includes("(template access)"));
    ok(memberValue.includes("M.y extends X<string>.y"));

    const metapropertyHover = await getHoverAtCursor(`
        model X<s extends Reflection.Scalar> {
          y: s;
        }

        model A<M extends X<string>> {
          z: M.y::ty┆pe;
        }

        op foo<s extends Reflection.Scalar>(): A<X<string>>;

        interface Operations<O extends Reflection.Operation> {
          get(): O::returnType;
        }

        interface Z extends Operations<foo<string>> {}
      `);
    const metapropertyValue = getHoverValue(metapropertyHover);
    ok(metapropertyValue);
    ok(metapropertyValue.includes("(template access)"));
    ok(metapropertyValue.includes("M.y::type extends string"));

    const returnTypeHover = await getHoverAtCursor(`
        model X<s extends Reflection.Scalar> {
          y: s;
        }

        model A<M extends X<string>> {
          z: M.y::type;
        }

        op foo<s extends Reflection.Scalar>(): A<X<string>>;

        interface Operations<O extends Reflection.Operation> {
          get(): O::ret┆urnType;
        }

        interface Z extends Operations<foo<string>> {}
      `);
    const returnTypeValue = getHoverValue(returnTypeHover);
    ok(returnTypeValue);
    ok(returnTypeValue.includes("(template access)"));
    ok(returnTypeValue.includes("O::returnType extends unknown"));
  });
});

describe("$provideTypeInfo hook", () => {
  it("appends info contributed by a library to the hover, separated by a horizontal rule", async () => {
    const hover = await getHoverAtCursorWithInfoHook(`
        import "./info.js";
        op wr┆ite(): void;
      `);
    const value = getHoverValue(hover);
    ok(value);
    ok(
      value.endsWith("\n\n---\n\nop-info:write"),
      `Expected info separated from the signature by a horizontal rule, got: ${value}`,
    );
  });

  it("does not add anything when the provider returns undefined for the type", async () => {
    const hover = await getHoverAtCursorWithInfoHook(`
        import "./info.js";
        model Fo┆o {}
      `);
    const value = getHoverValue(hover);
    ok(value);
    ok(!value.includes("op-info:"), `Expected no info entry, got: ${value}`);
  });
});

async function getHoverAtCursor(sourceWithCursor: string): Promise<Hover | undefined> {
  const { source, pos } = extractCursor(sourceWithCursor);
  const testHost = await createTestServerHost();
  testHost.addJsFile("dec-types.js", {
    $single: () => {},
  });
  const textDocument = testHost.addOrUpdateDocument("test.tsp", source);
  return await testHost.server.getHover({
    textDocument,
    position: textDocument.positionAt(pos),
  });
}

async function getHoverAtCursorWithInfoHook(sourceWithCursor: string): Promise<Hover | undefined> {
  const { source, pos } = extractCursor(sourceWithCursor);
  const testHost = await createTestServerHost();
  testHost.addOrUpdateDocument(
    "tspconfig.yaml",
    `kind: project\nfeatures:\n  - type-info-provider\n`,
  );
  testHost.addJsFile("info.js", {
    $provideTypeInfo: ({ target }: { target: { kind: string; name?: string } }) =>
      target.kind === "Operation" ? { content: `op-info:${target.name}` } : undefined,
  });
  const textDocument = testHost.addOrUpdateDocument("test.tsp", source);
  return await testHost.server.getHover({
    textDocument,
    position: textDocument.positionAt(pos),
  });
}

/** Normalize hover contents into a single comparable string for assertions. */
function getHoverValue(hover: Hover | undefined): string | undefined {
  if (!hover) return undefined;
  const contents = hover.contents;
  if (typeof contents === "string") {
    return contents;
  }
  if (Array.isArray(contents)) {
    return contents.map((x) => (typeof x === "string" ? x : x.value)).join("\n");
  }
  return contents.value;
}
