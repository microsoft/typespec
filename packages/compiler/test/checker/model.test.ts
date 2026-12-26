import { deepStrictEqual, match, ok, strictEqual } from "assert";
import { describe, expect, it, vi } from "vitest";
import { isTemplateDeclaration } from "../../src/core/type-utils.js";
import type { Model, Type } from "../../src/core/types.js";
import { SyntaxKind } from "../../src/core/types.js";
import { Numeric, getDoc, isArrayModelType, isRecordModelType } from "../../src/index.js";
import {
  expectDiagnosticEmpty,
  expectDiagnostics,
  extractCursor,
  extractSquiggles,
  mockFile,
  t,
} from "../../src/testing/index.js";
import { Tester } from "../tester.js";

it("allow template parameters passed into decorators", async () => {
  let t1: any, t2: any;

  const { B, C } = await Tester.files({
    "dec.js": mockFile.js({
      $myDec(p: any, _t: any, _t1: Model, _t2: Model) {
        t1 = _t1;
        t2 = _t2;
      },
    }),
  }).import("./dec.js").compile(t.code`
      model ${t.model("B")} { }
      model ${t.model("C")} { }
      @myDec(T1, T2)
      model A<T1,T2> {

      }
      alias _ = A<B, C>;
      `);

  strictEqual(t1, B);
  strictEqual(t2, C);
});

it("doesn't allow duplicate properties", async () => {
  const diagnostics = await Tester.diagnose(`
      model A { x: int32; x: int32; }
      `);
  strictEqual(diagnostics.length, 1);
  match(diagnostics[0].message, /Model A already has a property/);
});

it("emit single error when there is an invalid ref in a templated type", async () => {
  const diagnostics = await Tester.diagnose(`
        model A<T> {t: T, invalid: notValidType }

        model Bar {
          instance1: A<string>;
          instance2: A<int32>;
        }
        `);
  expectDiagnostics(diagnostics, [
    {
      code: "invalid-ref",
      message: "Unknown identifier notValidType",
    },
  ]);
});

describe("property defaults", () => {
  describe("set defaultValue", () => {
    const testCases: [string, string, { kind: string; value: any }][] = [
      ["boolean", `false`, { kind: "BooleanValue", value: false }],
      ["boolean", `true`, { kind: "BooleanValue", value: true }],
      ["string", `"foo"`, { kind: "StringValue", value: "foo" }],
      ["int32", `123`, { kind: "NumericValue", value: Numeric("123") }],
      ["int32 | null", `null`, { kind: "NullValue", value: null }],
    ];

    it.each(testCases)(`foo?: %s = %s`, async (type, defaultValue, expectedValue) => {
      const { foo } = await Tester.compile(t.code`
          model A { ${t.modelProperty("foo")}?: ${type} = ${defaultValue} }
          `);
      strictEqual(foo.defaultValue?.valueKind, expectedValue.kind);
      expect((foo.defaultValue as any).value).toMatchObject(expectedValue.value);
    });

    it(`foo?: string[] = #["abc"]`, async () => {
      const { foo } = await Tester.compile(t.code`
        model A { ${t.modelProperty("foo")}?: string[] = #["abc"] }
        `);
      strictEqual(foo.defaultValue?.valueKind, "ArrayValue");
    });

    it(`foo?: {name: string} = #{name: "abc"}`, async () => {
      const { foo } = await Tester.compile(t.code`
        model A { ${t.modelProperty("foo")}?: {name: string} = #{name: "abc"} }
        `);
      strictEqual(foo.defaultValue?.valueKind, "ObjectValue");
    });

    it(`assign scalar for primitive types if not yet`, async () => {
      const { foo } = await Tester.compile(t.code`
        const a = 123;
        model A { ${t.modelProperty("foo")}?: int32 = a }
        `);
      strictEqual(foo.defaultValue?.valueKind, "NumericValue");
      strictEqual(foo.defaultValue.scalar?.kind, "Scalar");
      strictEqual(foo.defaultValue.scalar?.name, "int32");
    });

    it(`foo?: Enum = Enum.up`, async () => {
      const { foo } = await Tester.compile(t.code`
        model A { ${t.modelProperty("foo")}?: TestEnum = TestEnum.up }
        enum TestEnum {up, down}
        `);
      strictEqual(foo.defaultValue?.valueKind, "EnumValue");
      deepStrictEqual(foo.defaultValue?.value.kind, "EnumMember");
      deepStrictEqual(foo.defaultValue?.value.name, "up");
    });

    it(`foo?: Union = Union.up`, async () => {
      const { foo } = await Tester.compile(t.code`
        model A { ${t.modelProperty("foo")}?: Direction = Direction.up }
        union Direction {up: "up-value", down: "down-value"}
        `);
      strictEqual(foo.defaultValue?.valueKind, "StringValue");
      deepStrictEqual(foo.defaultValue?.value, "up-value");
    });
  });

  describe("using a template parameter", () => {
    it(`set it with valid constraint`, async () => {
      const { Test } = await Tester.compile(t.code`
        model A<T extends valueof string> { foo?: string = T }
        model ${t.model("Test")} is A<"Abc">;
        `);
      const foo = Test.properties.get("foo")!;
      strictEqual(foo.defaultValue?.valueKind, "StringValue");
    });

    it(`set it with valid passthrough template constraint`, async () => {
      const diagnostics = await Tester.diagnose(`
          model X<V extends valueof uint32> {
            i: uint32 = V;
          }

          model Y<V extends valueof uint32> {
            x: X<V>;
          }
        `);
      expectDiagnosticEmpty(diagnostics);
    });

    it(`error if constraint is not compatible with property type`, async () => {
      const diagnostics = await Tester.diagnose(`
        model A<T extends valueof int32> { foo?: string = T }
        `);
      expectDiagnostics(diagnostics, {
        code: "unassignable",
        message: "Type 'int32' is not assignable to type 'string'",
      });
    });
  });
});

describe("doesn't allow a default of different type than the property type", () => {
  const testCases: [string, string, string][] = [
    ["string", "123", "Type '123' is not assignable to type 'string'"],
    ["int32", `"foo"`, `Type '"foo"' is not assignable to type 'int32'`],
    ["boolean", `"foo"`, `Type '"foo"' is not assignable to type 'boolean'`],
    ["string[]", `#["foo", 123]`, `Type '123' is not assignable to type 'string'`],
    [`"foo" | "bar"`, `"foo1"`, `Type '"foo1"' is not assignable to type '"foo" | "bar"'`],
  ];

  for (const [type, defaultValue, errorMessage] of testCases) {
    it(`foo?: ${type} = ${defaultValue}`, async () => {
      const diagnostics = await Tester.diagnose(`
          model A { foo?: ${type} = ${defaultValue} }
          `);
      expectDiagnostics(diagnostics, {
        code: "unassignable",
        message: errorMessage,
      });
    });
  }
});

it(`emit diagnostic when using non value type as default value`, async () => {
  const { source, pos } = extractCursor(`
    model Foo<D> {
      prop?: string = ┆D;
    }
    `);
  const diagnostics = await Tester.diagnose(source);
  expectDiagnostics(diagnostics, {
    code: "expect-value",
    message: "D refers to a type, but is being used as a value here.",
    pos,
  });
});

it(`doesn't emit additional diagnostic when type is an error`, async () => {
  const diagnostics = await Tester.diagnose(`
        model A { foo?: bool = false }
      `);
  expectDiagnostics(diagnostics, [{ code: "invalid-ref", message: "Unknown identifier bool" }]);
});

describe("link model with its properties", () => {
  it("provides parent model of properties", async () => {
    const { A, B } = await Tester.compile(t.code`
        model ${t.model("A")} {
          pA: int32;
        }

        model ${t.model("B")} {
          pB: int32;

        }
        `);

    strictEqual(A.properties.get("pA")?.model, A);
    strictEqual(B.properties.get("pB")?.model, B);
  });

  it("property merged via intersection", async () => {
    const { Test } = await Tester.compile(t.code`
      model A {
        a: string;
      }
      model B {
        b: string;
      }

      model ${t.model("Test")} {prop: A & B}
      `);
    const AB = Test.properties.get("prop")?.type;

    strictEqual(AB?.kind, "Model" as const);
    strictEqual(AB.properties.get("a")?.model, AB);
    strictEqual(AB.properties.get("b")?.model, AB);
  });

  it("property copied via spread", async () => {
    const { Test } = await Tester.compile(t.code`
      model Foo {
        prop: string;
      }

      model ${t.model("Test")} {...Foo}
      `);
    strictEqual(Test.properties.get("prop")?.model, Test);
  });

  it("property copied via `is`", async () => {
    const { Test } = await Tester.compile(t.code`
      model Foo {
        prop: string;
      }

      model ${t.model("Test")} is Foo;
      `);
    strictEqual(Test.properties.get("prop")?.model, Test);
  });
});

describe("with extends", () => {
  it("allow subtype to override parent property if subtype is assignable to parent type", async () => {
    await Tester.compile(`
        model A { x: int32 }
        model B extends A { x: int16 };

        model Car { kind: string };
        model Ford extends Car { kind: "Ford" };
        `);
  });

  it("alllow subtype overriding of union", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { x: 1 | 2 | 3 }
        model B extends A { x: 2 };

        model Car { kind: "Ford" | "Toyota" };
        model Ford extends Car { kind: "Ford" };
        `);
    expectDiagnosticEmpty(diagnostics);
  });

  it("alllow subtype overriding of Record", async () => {
    const diagnostics = await Tester.diagnose(`
        model Named {
          name: string;
        }

        model A { x: Named }
        model B extends A { x: {name: "B"} };
        `);
    expectDiagnosticEmpty(diagnostics);
  });

  it("disallow subtype overriding parent property if subtype is not assignable to parent type", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { x: int16 }
        model B extends A { x: int32 };

        model Car { kind: string };
        model Ford extends Car { kind: int32 };
        `);
    expectDiagnostics(diagnostics, [
      {
        code: "override-property-mismatch",
        message:
          "Model has an inherited property named x of type int32 which cannot override type int16",
      },
      {
        code: "override-property-mismatch",
        message:
          "Model has an inherited property named kind of type int32 which cannot override type string",
      },
    ]);
  });

  it("disallows subtype overriding required parent property with optional property", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { x: int32; }
        model B extends A { x?: int32; }
        `);

    expectDiagnostics(diagnostics, [
      {
        code: "override-property-mismatch",
        severity: "error",
        message:
          "Model has a required inherited property named x which cannot be overridden as optional",
      },
    ]);
  });

  it("disallows subtype overriding required parent property with optional through multiple levels of inheritance", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { x: int32; }
        model B extends A { }
        model C extends B { x?: int16; }
        `);

    expectDiagnostics(diagnostics, [
      {
        code: "override-property-mismatch",
        severity: "error",
        message:
          "Model has a required inherited property named x which cannot be overridden as optional",
      },
    ]);
  });

  it("shows both errors when an override is optional and not assignable", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { x: int32; }
        model B extends A { x?: string; }
        `);

    expectDiagnostics(diagnostics, [
      {
        code: "override-property-mismatch",
        severity: "error",
        message:
          "Model has an inherited property named x of type string which cannot override type int32",
      },
      {
        code: "override-property-mismatch",
        severity: "error",
        message:
          "Model has a required inherited property named x which cannot be overridden as optional",
      },
    ]);
  });

  it("allow multiple overrides", async () => {
    await Tester.compile(`
        model A { x: int64 };
        model B extends A { x: int32 };
        model C extends B { x: int16 };
        `);
  });

  it("ensure subtype overriding is not shadowed", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { x: int64 };
        model B extends A { x: int16 };
        model C extends B { x: int32 };
        `);
    expectDiagnostics(diagnostics, [
      {
        code: "override-property-mismatch",
        message:
          "Model has an inherited property named x of type int32 which cannot override type int16",
      },
    ]);
  });

  it("removes decorators not specified on derived type that are on the base type", async () => {
    const { Widget } = await Tester.compile(t.code`
        model Base { @doc("Base") h: string;}
        model ${t.model("Widget")} extends Base { h: "test";}
        `);
    strictEqual(Widget.decorators.length, 0);
    strictEqual((Widget.properties.get("h")!.type as any)!.value, "test");
  });

  it("allow intersection of model with overridden property", async () => {
    const { foo } = await Tester.compile(t.code`
        model Base {prop: string;}
        model Widget extends Base {prop: "test";}
        op ${t.op("foo")}(): Widget & {};
        `);
    strictEqual(((foo.returnType as Model).properties.get("prop")!.type as any)!.value, "test");
  });

  it("allow spreading of model with overridden property", async () => {
    const { Spread } = await Tester.compile(t.code`
        model Base {h1: string}
        model Widget extends Base {h1: "test"}
        model ${t.model("Spread")} {...Widget}
        `);
    strictEqual((Spread.properties.get("h1")!.type as any)!.value, "test");
  });

  it("keeps reference of children", async () => {
    const { Pet, Dog, Cat } = await Tester.compile(t.code`
        model ${t.model("Pet")} {
          name: true;
        }

        model ${t.model("Cat")} extends Pet {
          meow: true;
        }

        model ${t.model("Dog")} extends Pet {
          bark: true;
        }
        `);
    ok(Pet.derivedModels);
    strictEqual(Pet.derivedModels.length, 2);
    strictEqual(Pet.derivedModels[0], Cat);
    strictEqual(Pet.derivedModels[1], Dog);
  });

  it("keeps reference of children with templates", async () => {
    const { Pet, Dog, Cat } = await Tester.compile(t.code`
        model ${t.model("Pet")} {
          name: true;
        }

        model TPet<T> extends Pet {
          t: T;
        }

        model ${t.model("Cat")} is TPet<string> {
          meow: true;
        }

        model ${t.model("Dog")} is TPet<string> {
          bark: true;
        }
        `);
    strictEqual(Pet.derivedModels.length, 4);
    strictEqual(Pet.derivedModels[0].name, "TPet");
    ok(isTemplateDeclaration(Pet.derivedModels[0]));

    strictEqual(Pet.derivedModels[1].name, "TPet");
    ok(Pet.derivedModels[1].templateMapper?.args);
    ok("kind" in Pet.derivedModels[1].templateMapper!.args[0]);
    strictEqual(Pet.derivedModels[1].templateMapper.args[0].kind, "Scalar");
    strictEqual(Pet.derivedModels[1].templateMapper.args[0].name, "string");

    strictEqual(Pet.derivedModels[2], Cat);
    strictEqual(Pet.derivedModels[3], Dog);
  });

  it("emit error when extends non model", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends (string | int32) {}
        `);
    expectDiagnostics(diagnostics, {
      code: "extend-model",
      message: "Models must extend other models.",
    });
  });

  it("emit error when extend model expression", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends {name: string} {}
        `);
    expectDiagnostics(diagnostics, {
      code: "extend-model",
      message: "Models cannot extend model expressions.",
    });
  });

  it("emit error when extend model expression via alias", async () => {
    const diagnostics = await Tester.diagnose(`
        alias B = {name: string};
        model A extends B {}
        `);
    expectDiagnostics(diagnostics, {
      code: "extend-model",
      message: "Models cannot extend model expressions.",
    });
  });

  it("emit error when extends itself", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends A {}
        `);
    strictEqual(diagnostics.length, 1);
    strictEqual(diagnostics[0].message, "Type 'A' recursively references itself as a base type.");
  });

  it("emit error when extends circular reference", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends B {}
        model B extends A {}
        `);
    strictEqual(diagnostics.length, 1);
    strictEqual(diagnostics[0].message, "Type 'A' recursively references itself as a base type.");
  });

  it("emit error when extends circular reference with alias - case 1", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends B {}
        model C extends A {}
        alias B = C;
        `);
    expectDiagnostics(diagnostics, {
      code: "circular-base-type",
      message: "Type 'A' recursively references itself as a base type.",
    });
  });

  it("emit error when extends circular reference with alias - case 2", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends B {}
        alias B = A;
        `);
    expectDiagnostics(diagnostics, {
      code: "circular-base-type",
      message: "Type 'A' recursively references itself as a base type.",
    });
  });

  it("emit error when model is circular reference with alias", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is B;
        model C is A;
        alias B = C;
        `);
    expectDiagnostics(diagnostics, {
      code: "circular-base-type",
      message: "Type 'A' recursively references itself as a base type.",
    });
  });
  it("emit error when model is circular reference with alias - case 2", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is B;
        alias B = A;
        `);
    expectDiagnostics(diagnostics, {
      code: "circular-base-type",
      message: "Type 'A' recursively references itself as a base type.",
    });
  });

  it("emit no error when extends has property to base model", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends B {}
        model B {
          a: A
        }
        `);
    expectDiagnosticEmpty(diagnostics);
  });
});

describe("with is", () => {
  it("keeps reference to source model in sourceModel", async () => {
    const { A, B } = await Tester.compile(t.code`
        model ${t.model("A")} { }
        model ${t.model("B")} is A { };
        `);
    strictEqual(B.sourceModel, A);
  });

  it("keeps reference to source model in sourceModels", async () => {
    const { A, B, pos } = await Tester.compile(t.code`
        model ${t.model("A")} {}
        model ${t.model("B")} is /*ASource*/A;
      `);
    expect(B.sourceModels).toHaveLength(1);
    strictEqual(B.sourceModels[0].model, A);
    strictEqual(B.sourceModels[0].usage, "is");
    strictEqual(B.sourceModels[0].node?.kind, SyntaxKind.TypeReference);
    strictEqual(B.sourceModels[0].node.pos, pos.ASource.pos);
  });

  it("copies decorators", async () => {
    const blues = new WeakSet();
    const reds = new WeakSet();
    const { B } = await Tester.files({
      "dec.js": mockFile.js({
        $blue(p: any, _t: Type) {
          blues.add(_t);
        },
        $red(p: any, _t: Type) {
          reds.add(_t);
        },
      }),
    }).import("./dec.js").compile(t.code`
        @blue model A { }
        @red model ${t.model("B")} is A { };
        `);
    ok(blues.has(B));
    ok(reds.has(B));
  });

  it("copies properties", async () => {
    const { B } = await Tester.compile(t.code`
        model A { x: int32 }
        model ${t.model("B")} is A { y: string };
        `);
    ok(B.properties.has("x"));
    ok(B.properties.has("y"));
  });

  it("copies heritage", async () => {
    const { A, C } = await Tester.compile(t.code`
        model ${t.model("A")} { x: int32 }
        model B extends A { y: string };
        model ${t.model("C")} is B { }
        `);
    strictEqual(C.baseModel, A);
    strictEqual(A.derivedModels[1], C);
  });

  it("model is accept array expression", async () => {
    const { A } = await Tester.compile(t.code`
        model ${t.model("A")} is string[];
        `);
    ok(isArrayModelType(A));
  });

  it("model is accept array expression of complex type", async () => {
    const { A } = await Tester.compile(t.code`
        model ${t.model("A")} is (string | int32)[];
        `);
    ok(isArrayModelType(A));
    strictEqual(A.indexer.value.kind, "Union");
  });

  // https://github.com/microsoft/typespec/issues/2826
  describe("ensure the target model is completely resolved before spreading", () => {
    it("declared before", async () => {
      const { B } = await Tester.compile(t.code`
          model ${t.model("B")} is A;
          model A {
            b: B;
            prop: string;
          }
        
        `);
      expect(B.properties.has("b")).toBe(true);
      expect(B.properties.has("prop")).toBe(true);
    });

    it("declared after", async () => {
      const { B } = await Tester.compile(t.code`
          model A {
            b: B;
            prop: string;
          }
          model ${t.model("B")} is A;
        `);
      expect(B.properties.has("b")).toBe(true);
      expect(B.properties.has("prop")).toBe(true);
    });
  });

  it("model is array cannot have properties", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is string[] {
          prop: string;
        }
        `);
    expectDiagnostics(diagnostics, {
      code: "no-array-properties",
      message: "Array models cannot have any properties.",
    });
  });

  it("model extends array cannot have properties", async () => {
    const diagnostics = await Tester.diagnose(`
        model A extends Array<string> {
          prop: string;
        }
        `);
    expectDiagnostics(diagnostics, {
      code: "no-array-properties",
      message: "Array models cannot have any properties.",
    });
  });

  it("model is/extends array cannot spread record properties", async () => {
    const diagnosticsIs = await Tester.diagnose(`
        model A is Array<string> {
          ...Record<int32>;
        }
        `);
    const diagnosticsExtends = await Tester.diagnose(`
        model A extends Array<string> {
          ...Record<int32>;
        }
        `);
    expectDiagnostics(diagnosticsIs, {
      code: "no-array-properties",
      message: "Array models cannot have any properties.",
    });
    expectDiagnostics(diagnosticsExtends, {
      code: "no-array-properties",
      message: "Array models cannot have any properties.",
    });
  });

  it("model extends array cannot spread model properties", async () => {
    const diagnostics = await Tester.diagnose(`
        model Source {
          name: string;
        }

        model A extends Array<string> {
          ...Source;
        }
        `);
    expectDiagnostics(diagnostics, {
      code: "no-array-properties",
      message: "Array models cannot have any properties.",
    });
  });

  it("doesn't allow duplicate properties", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { x: int32 }
        model B is A { x: int32 };
        `);
    strictEqual(diagnostics.length, 1);
    match(diagnostics[0].message, /Model B already has a property/);
  });

  it("emit error when is non model or array", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is (string | int32) {}
        `);
    expectDiagnostics(diagnostics, {
      code: "is-model",
      message: "Model `is` must specify another model.",
    });
  });

  it("emit error when is model expression", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is {name: string} {}
        `);
    expectDiagnostics(diagnostics, {
      code: "is-model",
      message: "Model `is` cannot specify a model expression.",
    });
  });
  it("emit only is-model error for model expression and later reference", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is { x: int32 };
        model B is A;
        `);
    strictEqual(diagnostics.length, 1);
    expectDiagnostics(diagnostics, {
      code: "is-model",
      message: "Model `is` cannot specify a model expression.",
    });
  });

  it("emit only is-model error for non-model expression and later reference", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is "hello";
        model B is A;
        `);
    strictEqual(diagnostics.length, 1);
    expectDiagnostics(diagnostics, {
      code: "is-model",
      message: "Model `is` must specify another model.",
    });
  });

  it("emit error when is model expression via alias", async () => {
    const diagnostics = await Tester.diagnose(`
        alias B = {name: string};
        model A is B {}
        `);
    expectDiagnostics(diagnostics, {
      code: "is-model",
      message: "Model `is` cannot specify a model expression.",
    });
  });

  it("emit error when is itself", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is A {}
        `);
    strictEqual(diagnostics.length, 1);
    strictEqual(diagnostics[0].message, "Type 'A' recursively references itself as a base type.");
  });

  it("emit single error when is itself as a templated with multiple instantiations", async () => {
    const diagnostics = await Tester.diagnose(`
        model A<T> is A<T> {}

        model Bar {
          instance1: A<string>;
          instance2: A<int32>;
        }
        `);
    expectDiagnostics(diagnostics, [
      {
        code: "circular-base-type",
        message: "Type 'A' recursively references itself as a base type.",
      },
    ]);
  });

  it("emit error when 'is' has circular reference", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is B {}
        model B is A {}
        `);
    strictEqual(diagnostics.length, 1);
    strictEqual(diagnostics[0].message, "Type 'A' recursively references itself as a base type.");
  });

  it("emit error when 'is' circular reference via extends", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is B {}
        model B extends A {}
        `);
    strictEqual(diagnostics.length, 1);
    strictEqual(diagnostics[0].message, "Type 'A' recursively references itself as a base type.");
  });

  it("emit no error when extends has property to base model", async () => {
    const diagnostics = await Tester.diagnose(`
        model A is B {}
        model B {
          a: A
        }
        `);
    expectDiagnosticEmpty(diagnostics);
  });

  it("resolve recursive template types", async () => {
    const { B, C } = await Tester.compile(t.code`
        model A<T> {
          c: T;
          b: B
        }
        model ${t.model("B")} is A<string> {}
        model ${t.model("C")} is A<int32> {}
        `);
    strictEqual(B.properties.size, 2);
    strictEqual((B.properties.get("c")?.type as any).name, "string");
    strictEqual((B.properties.get("b")?.type as any).name, "B");

    strictEqual(C.properties.size, 2);
    strictEqual((C.properties.get("c")?.type as any).name, "int32");
    strictEqual((C.properties.get("b")?.type as any).name, "B");
  });

  it("resolves a recursive template model when the recursion is also templated", async () => {
    const $observe = vi.fn();
    const { Result } = await Tester.files({
      "utils.js": mockFile.js({
        $observe,
      }),
    }).import("./utils.js").compile(t.code`
        model A<T> {
          b: T;
          c: C<string>;
        }

        @observe
        model C<U> is A<int32> {
          d: U;
        }

        model ${t.model("Result")} is A<boolean>;
        `);

    ok(Result);
    strictEqual(Result.properties.size, 2);
    strictEqual((Result.properties.get("b")?.type as any).name, "boolean");
    const cProp = Result.properties.get("c")?.type;
    ok(cProp);
    ok(cProp.kind === "Model");
    strictEqual(cProp.properties.size, 3);
    strictEqual((cProp.properties.get("b")?.type as any).name, "int32");
    strictEqual((cProp.properties.get("c")?.type as any).name, "C");
    strictEqual((cProp.properties.get("d")?.type as any).name, "string");

    // Just checking that the inner layer is identical
    const innerCProp = cProp.properties.get("c")?.type;
    strictEqual(innerCProp, cProp);

    expect($observe).toHaveBeenCalledTimes(1);
  });

  it("resolves a cyclic recursion with a property aliased to a recursive spread", async () => {
    const $observe = vi.fn();
    const { Result } = await Tester.files({
      "utils.js": mockFile.js({
        $observe,
      }),
    }).import("./utils.js").compile(t.code`
        model X<T> {
          prop: T;
          y: Y<T>;
        }

        model Y<T> is X<string> {
          extra: Z<T>;
        }

        alias Z<T> = {
          @observe foo: T;
          ...X<string>
        };

        model ${t.model("Result")} is X<int32>;
        `);

    ok(Result);
    strictEqual(Result.properties.size, 2);
    strictEqual((Result.properties.get("prop")?.type as any).name, "int32");
    const yProp = Result.properties.get("y")?.type;
    ok(yProp);
    ok(yProp.kind === "Model");
    strictEqual(yProp.properties.size, 3);
    strictEqual((yProp.properties.get("prop")?.type as any).name, "string");
    const zProp = yProp.properties.get("extra")?.type;
    ok(zProp);
    ok(zProp.kind === "Model");
    strictEqual(zProp.properties.size, 3);
    strictEqual((zProp.properties.get("foo")?.type as any).name, "int32");
    strictEqual((zProp.properties.get("y")?.type as any).name, "Y");
    strictEqual((zProp.properties.get("prop")?.type as any).name, "string");

    const innerXFromZ = zProp.properties.get("y")?.type;
    ok(innerXFromZ);
    ok(innerXFromZ.kind === "Model");
    strictEqual(innerXFromZ.properties.size, 3);
    strictEqual((innerXFromZ.properties.get("prop")?.type as any).name, "string");
    const innerYFromZ = innerXFromZ.properties.get("y")?.type;
    ok(innerYFromZ);
    ok(innerYFromZ.kind === "Model");
    strictEqual(innerYFromZ.properties.size, 3);
    strictEqual((innerYFromZ.properties.get("prop")?.type as any).name, "string");
    const innerZFromZ = innerYFromZ.properties.get("extra")?.type;
    ok(innerZFromZ);
    ok(innerZFromZ.kind === "Model");
    strictEqual(innerZFromZ.properties.size, 3);
    strictEqual((innerZFromZ.properties.get("foo")?.type as any).name, "string");
    strictEqual((innerZFromZ.properties.get("y")?.type as any).name, "Y");
    strictEqual((innerZFromZ.properties.get("prop")?.type as any).name, "string");

    // Called twice, once for Z<string> and once for Z<int32>
    expect($observe).toHaveBeenCalledTimes(2);
  });
});

describe("spread", () => {
  it("can decorate spread properties independently", async () => {
    const { Base, Spread, program } = await Tester.compile(t.code`
        model ${t.model("Base")} {@doc("base doc") one: string}
        model ${t.model("Spread")} {...Base}

        @@doc(Spread.one, "override for spread");
        `);
    strictEqual(getDoc(program, Spread.properties.get("one")!), "override for spread");
    strictEqual(getDoc(program, Base.properties.get("one")!), "base doc");
  });

  it("keeps reference to source model in sourceModels", async () => {
    const { A, B, C, pos } = await Tester.compile(t.code`
        model ${t.model("A")} { one: string }
        model ${t.model("B")} { two: string }
        model ${t.model("C")} {.../*ASpread*/A, .../*BSpread*/B}
        `);
    expect(C.sourceModels).toHaveLength(2);
    strictEqual(C.sourceModels[0].model, A);
    strictEqual(C.sourceModels[0].usage, "spread");
    strictEqual(C.sourceModels[0].node?.kind, SyntaxKind.TypeReference);
    strictEqual(C.sourceModels[0].node.pos, pos.ASpread.pos);
    strictEqual(C.sourceModels[1].model, B);
    strictEqual(C.sourceModels[1].usage, "spread");
    strictEqual(C.sourceModels[1].node?.kind, SyntaxKind.TypeReference);
    strictEqual(C.sourceModels[1].node.pos, pos.BSpread.pos);
  });

  it("can spread a Record<T>", async () => {
    const { Test } = await Tester.compile(t.code`
        model ${t.model("Test")} {...Record<int32>;}
        `);
    ok(isRecordModelType(Test));
    strictEqual(Test.indexer?.key.name, "string");
    strictEqual(Test.indexer?.value.kind, "Scalar");
    strictEqual(Test.indexer?.value.name, "int32");
  });

  it("can spread a Record<T> with different value than existing props", async () => {
    const { Test } = await Tester.compile(t.code`
        model ${t.model("Test")} {
          name: string;
          ...Record<int32>;
        }
        `);
    ok(isRecordModelType(Test));
    const nameProp = Test.properties.get("name");
    strictEqual(nameProp?.type.kind, "Scalar");
    strictEqual(nameProp?.type.name, "string");
    strictEqual(Test.indexer?.key.name, "string");
    strictEqual(Test.indexer?.value.kind, "Scalar");
    strictEqual(Test.indexer?.value.name, "int32");
  });

  it("can spread different records", async () => {
    const { Test } = await Tester.compile(t.code`
        model ${t.model("Test")} {
          ...Record<int32>;
          ...Record<string>;
        }
        `);
    ok(isRecordModelType(Test));
    strictEqual(Test.indexer?.key.name, "string");
    const indexerValue = Test.indexer?.value;
    strictEqual(indexerValue.kind, "Union");
    const options = [...indexerValue.variants.values()].map((x) => x.type);
    strictEqual(options[0].kind, "Scalar");
    strictEqual(options[0].name, "int32");
    strictEqual(options[1].kind, "Scalar");
    strictEqual(options[1].name, "string");
  });

  it("emit diagnostic if spreading an T[]", async () => {
    const diagnostics = await Tester.diagnose(`
        model Test {...Array<int32>;}
        `);
    expectDiagnostics(diagnostics, {
      code: "spread-model",
      message: "Cannot spread properties of non-model type.",
    });
  });

  // https://github.com/microsoft/typespec/issues/6983
  it("emits a diagnostic when derived model spreads incompatible Record", async () => {
    const { source, pos, end } = extractSquiggles(`
      model A {
        ...Record<string>;
      }
      model B extends A {
        ~~~...Record<int32>~~~;
      }
    `);
    const diagnostics = await Tester.diagnose(source);
    expectDiagnostics(diagnostics, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      pos,
      end,
    });
  });

  it("allows derived model to narrow inherited Record to literal subtype", async () => {
    const { B } = await Tester.compile(t.code`
      model A {
        ...Record<string>;
      }
      model ${t.model("B")} extends A {
        ...Record<"abc">;
      }
    `);
    ok(isRecordModelType(B));
    strictEqual(B.indexer?.value.kind, "String");
    strictEqual(B.indexer?.value.value, "abc");
  });

  it("emits a diagnostic when derived model widens inherited Record", async () => {
    const { source, pos, end } = extractSquiggles(`
      model A {
        ...Record<string>;
      }
      model B extends A {
        ~~~...Record<string | int32>~~~;
      }
    `);
    const diagnostics = await Tester.diagnose(source);
    expectDiagnostics(diagnostics, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'string | int32' is not assignable to type 'string'",
      pos,
      end,
    });
  });

  it("validates derived Record spread against nearest inherited indexer", async () => {
    const validDiagnostics = await Tester.diagnose(`
      model A {
        ...Record<string>;
      }
      model B extends A {
        ...Record<"a" | "b">;
      }
      model C extends B {
        ...Record<"a">;
      }
    `);
    expectDiagnosticEmpty(validDiagnostics);

    const { source, pos, end } = extractSquiggles(`
      model A {
        ...Record<string>;
      }
      model B extends A {
        ...Record<"a" | "b">;
      }
      model C extends B {
        ~~~...Record<"c">~~~;
      }
    `);
    const invalidDiagnostics = await Tester.diagnose(source);
    expectDiagnostics(invalidDiagnostics, {
      code: "incompatible-indexer",
      message:
        'Property is incompatible with indexer:\n  Type \'"c"\' is not assignable to type \'"a" | "b"\'',
      pos,
      end,
    });
  });

  it("reports diagnostic on offending spread when derived model has multiple record spreads", async () => {
    const { source, pos, end } = extractSquiggles(`
      model A {
        ...Record<string>;
      }
      model B extends A {
        ...Record<"a">;
        ~~~...Record<int32>~~~;
      }
    `);
    const diagnostics = await Tester.diagnose(source);
    expectDiagnostics(diagnostics, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      pos,
      end,
    });
  });

  it("does not cascade diagnostics to further-derived models when derived Record spread is invalid", async () => {
    const { source, pos, end } = extractSquiggles(`
      model A {
        ...Record<string>;
      }
      model B extends A {
        ~~~...Record<int32>~~~;
      }
      model C extends B {
        x: "hello";
      }
    `);
    const diagnostics = await Tester.diagnose(source);
    expectDiagnostics(diagnostics, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      pos,
      end,
    });
  });

  it("avoids duplicate diagnostics when spread model has matching incompatible property and Record", async () => {
    const { source, pos, end } = extractSquiggles(`
      model Source {
        x: int32;
        ...Record<int32>;
      }
      model A {
        ...Record<string>;
      }
      model B extends A {
        ~~~...Source~~~;
      }
    `);
    const diagnostics = await Tester.diagnose(source);
    expectDiagnostics(diagnostics, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      pos,
      end,
    });
  });

  it("reports distinct diagnostics when spread model has different incompatible property or target indexer", async () => {
    const diffProp = await Tester.diagnose(`
      model Source {
        x: boolean;
        ...Record<int32>;
      }
      model A {
        ...Record<string>;
      }
      model B extends A {
        ...Source;
      }
    `);
    expectDiagnostics(diffProp, [
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'boolean' is not assignable to type 'string'",
      },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
    ]);

    const diffTarget = await Tester.diagnose(`
      model Base {
        ...Record<string>;
      }
      model Narrow extends Base {
        ...Record<"ok">;
      }
      model Source {
        x: int32;
        ...Record<int32>;
      }
      model Copy is Narrow {
        ...Source;
      }
    `);
    expectDiagnostics(diffTarget, [
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type '\"ok\"'",
      },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
    ]);
  });

  it("avoids duplicate diagnostics when spread model has equivalent anonymous union property and Record", async () => {
    const { source, pos, end } = extractSquiggles(`
      model Source {
        x: int32 | boolean;
        ...Record<int32 | boolean>;
      }
      model A {
        ...Record<string>;
      }
      model B extends A {
        ~~~...Source~~~;
      }
    `);
    const diagnostics = await Tester.diagnose(source);
    expectDiagnostics(diagnostics, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'int32 | boolean' is not assignable to type 'string'",
      pos,
      end,
    });
  });

  it("preserves identical property diagnostics from a spread model with a compatible Record", async () => {
    const withCompatibleRecord = await Tester.diagnose(`
      model Source {
        x: int32;
        y: int32;
        ...Record<string>;
      }
      model A {
        ...Record<string>;
      }
      model B extends A {
        ...Source;
      }
    `);
    expectDiagnostics(withCompatibleRecord, [
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
    ]);

    const separateSpreads = await Tester.diagnose(`
      model A {
        ...Record<string>;
      }
      model B extends A {
        ...Record<int32>;
        ...Record<int32>;
      }
    `);
    expectDiagnostics(separateSpreads, [
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
    ]);
  });

  it("retains mutually recursive record spreads in either order during recovery", async () => {
    for (const extra of ["", "...Record<int32>;"]) {
      const a = `model A extends Base { ...Record<B>; ${extra} }`;
      const b = "model B extends Base { ...Record<A>; }";
      for (const declarations of [a + b, b + a]) {
        const [{ Root }, diagnostics] = await Tester.compileAndDiagnose(t.code`
          model Base { ...Record<Base>; }
          ${declarations}
          model ${t.model("Root")} { a: A; b: B; }
        `);
        if (extra) {
          expectDiagnostics(diagnostics, { code: "incompatible-indexer", message: /int32/ });
        } else {
          expectDiagnosticEmpty(diagnostics);
        }
        const first = Root.properties.get("a")!.type as Model;
        const second = Root.properties.get("b")!.type as Model;
        ok(first.indexer?.value === second, "first.indexer?.value should reference second");
        ok(second.indexer?.value === first, "second.indexer?.value should reference first");
      }
    }
  });

  it("exposes a self-referential record indexer to decorators and finish callbacks", async () => {
    const seen: (Type | undefined)[] = [];
    const { Derived } = await Tester.files({
      "observe.js": mockFile.js({
        $observe(_: unknown, target: Model) {
          seen.push(target.indexer?.value);
          return {
            onTargetFinish() {
              seen.push(target.indexer?.value);
              return [];
            },
          };
        },
      }),
    }).import("./observe.js").compile(t.code`
      model Base { ...Record<Base>; }
      @observe model ${t.model("Derived")} extends Base { ...Record<Derived>; }
    `);
    strictEqual(seen.length, 2);
    ok(seen[0] === Derived, "seen[0] should reference Derived");
    ok(seen[1] === Derived, "seen[1] should reference Derived");
  });

  it("exposes pending indexers to decorators and finish callbacks on copies, spreads, and derived models", async () => {
    const observeAndCheck = async (
      code: string,
      expectedTargets: Record<string, string>,
      expectInvalid = false,
    ) => {
      const seen: { phase: string; target: string; valueName: string | undefined }[] = [];
      const [{ program }, diagnostics] = await Tester.files({
        "observe.js": mockFile.js({
          $observe(_: unknown, target: Model) {
            const getName = () =>
              target.indexer?.value.kind === "Model" || target.indexer?.value.kind === "Scalar"
                ? target.indexer.value.name
                : undefined;
            seen.push({ phase: "decorator", target: target.name, valueName: getName() });
            return {
              onTargetFinish() {
                seen.push({ phase: "onTargetFinish", target: target.name, valueName: getName() });
                return [];
              },
            };
          },
        }),
      })
        .import("./observe.js")
        .compileAndDiagnose(code);

      if (expectInvalid) {
        expectDiagnostics(diagnostics, { code: "incompatible-indexer" });
      } else {
        expectDiagnosticEmpty(diagnostics);
      }

      for (const [name, expected] of Object.entries(expectedTargets)) {
        const obs = seen.filter((s) => s.target === name);
        strictEqual(obs.length, 2, `expected 2 observations for ${name}`);
        deepStrictEqual(
          obs.map((s) => s.phase),
          ["decorator", "onTargetFinish"],
          `callback phases for ${name}`,
        );
        strictEqual(obs[0].valueName, expected, `decorator for ${name}`);
        strictEqual(obs[1].valueName, expected, `onTargetFinish for ${name}`);
        const finalModel = program.resolveTypeReference(name)[0] as Model;
        if (expectInvalid) {
          strictEqual(finalModel.indexer, undefined, `final ${name}.indexer should recover`);
        } else {
          ok(
            finalModel.indexer?.value.kind === "Model" ||
              finalModel.indexer?.value.kind === "Scalar",
          );
          strictEqual(finalModel.indexer.value.name, expected, `final ${name}.indexer`);
        }
      }
    };

    // Pending derived model consumed via `is` and spread across Source member and declaration orders
    for (const code of [
      `
        model Source { link: Derived; copy: Copy; }
        model Base { ...Record<unknown>; }
        model Derived extends Base { ...Record<Source>; }
        @observe model Copy is Derived {}
      `,
      `
        model Source { copy: Copy; link: Derived; }
        model Base { ...Record<unknown>; }
        model Derived extends Base { ...Record<Source>; }
        @observe model Copy is Derived {}
      `,
      `
        model Source { link: Derived; spread: Spread; }
        model Base { ...Record<unknown>; }
        model Derived extends Base { ...Record<Source>; }
        @observe model Spread { ...Derived; }
      `,
      `
        model Source { link: Derived; copy: Copy; spread: Spread; }
        model Base { ...Record<unknown>; }
        model Derived extends Base { ...Record<Source>; }
        @observe model Copy is Derived {}
        @observe model Spread { ...Derived; }
      `,
      `
        model Base { ...Record<unknown>; }
        model Derived extends Base { ...Record<Source>; }
        @observe model Copy is Derived {}
        @observe model Spread { ...Derived; }
        model Source { link: Derived; copy: Copy; spread: Spread; }
      `,
    ]) {
      const targets: Record<string, string> = {};
      if (code.includes("model Copy")) targets.Copy = "Source";
      if (code.includes("model Spread")) targets.Spread = "Source";
      await observeAndCheck(code, targets);
    }

    // Derived model checked while its base model is unfinished in either member order
    for (const baseDecl of [
      "model Base { ...Record<unknown>; ref: Derived; }",
      "model Base { ref: Derived; ...Record<unknown>; }",
    ]) {
      await observeAndCheck(
        `
          ${baseDecl}
          @observe model Derived extends Base { ...Record<string>; }
        `,
        { Derived: "string" },
      );
    }

    // Pending derived model consumed through an intersection alias in both operand and declaration orders
    for (const shapeForm of ["Derived & {}", "{} & Derived"]) {
      for (const sourceFirst of [true, false]) {
        const sourceDecl = "model Source { link: Derived; copy: Copy; spread: Spread; }";
        const body = `
          ${sourceFirst ? sourceDecl : ""}
          model Base { ...Record<unknown>; }
          model Derived extends Base { ...Record<Source>; }
          alias Shape = ${shapeForm};
          model Mid { ...Shape; }
          @observe model Copy is Mid {}
          @observe model Spread { ...Shape; }
          ${sourceFirst ? "" : sourceDecl}
        `;
        await observeAndCheck(body, { Copy: "Source", Spread: "Source" });
      }

      // Invalid derived spread clears provisional indexers on intersection-alias consumers
      await observeAndCheck(
        `
          model Source { link: Derived; copy: Copy; spread: Spread; }
          model Base { ...Record<string>; }
          model Derived extends Base { ...Record<Source>; }
          alias Shape = ${shapeForm};
          model Mid { ...Shape; }
          @observe model Copy is Mid {}
          @observe model Spread { ...Shape; }
        `,
        { Copy: "Source", Spread: "Source" },
        true,
      );
    }

    // Non-pending intersection-alias control
    await observeAndCheck(
      `
        model Target { x: string; }
        model Base { ...Record<unknown>; }
        model Derived extends Base { ...Record<Target>; }
        alias Shape = Derived & {};
        model Mid { ...Shape; }
        @observe model Copy is Mid {}
        @observe model Spread { ...Shape; }
      `,
      { Copy: "Target", Spread: "Target" },
    );

    // Invalid Derived rejects incompatible spread and recovers Copy/Spread to undefined
    await observeAndCheck(
      `
        model Source { link: Derived; copy: Copy; spread: Spread; }
        model Base { ...Record<string>; }
        model Derived extends Base { ...Record<Source>; }
        @observe model Copy is Derived {}
        @observe model Spread { ...Derived; }
      `,
      { Copy: "Source", Spread: "Source" },
      true,
    );
  });

  it("uses the final spread indexer for intersections, including after recovery", async () => {
    for (const valid of [true, false]) {
      const [{ Source }, diagnostics] = await Tester.compileAndDiagnose(t.code`
        model ${t.model("Source")} { link: Derived; result: Derived & {}; }
        model Base { ...Record<${valid ? "unknown" : "string"}>; }
        model Derived extends Base { ...Record<Source>; }
      `);
      const result = Source.properties.get("result")!.type as Model;
      if (valid) {
        expectDiagnosticEmpty(diagnostics);
        ok(result.indexer?.value === Source, "result.indexer?.value should reference Source");
      } else {
        expectDiagnostics(diagnostics, { code: "incompatible-indexer" });
        ok(!result.indexer, "The intersection should discard an invalid indexer");
      }
    }
  });

  it("checks chained nested multi-indexer intersections against resolved pending indexer values", async () => {
    const [{ Source, Consumer }, okDiags] = await Tester.compileAndDiagnose(t.code`
      model Base { ...Record<unknown>; }
      model V1 extends Base { a: Source; ...Record<Source>; }
      model V2 extends Base { b: Source; ...Record<Source>; }
      model D1 { ...Record<V1>; }
      model D2 { ...Record<V2>; }
      model OkHolder { a: Source; b: Source; extra: Source; ...Record<Source>; }
      model C { h: OkHolder; }
      alias Inter12 = D1 & D2;
      alias Chained = Inter12 & C;
      model ${t.model("Consumer")} { ...Chained; }
      model ${t.model("Source")} { req: string; link1: V1; link2: V2; chained: Chained; }
    `);
    expectDiagnosticEmpty(okDiags);
    ok(Consumer.indexer?.value.kind === "Model");
    ok(Consumer.indexer.value.indexer?.value === Source);

    const [, badDiags] = await Tester.compileAndDiagnose(`
      model Base { ...Record<unknown>; }
      model V1 extends Base { a: Source; ...Record<Source>; }
      model V2 extends Base { b: Source; ...Record<Source>; }
      model D1 { ...Record<V1>; }
      model D2 { ...Record<V2>; }
      model BadHolder { a: Source; b: Source; ...Record<int32>; }
      model C { h: BadHolder; }
      alias Inter12 = D1 & D2;
      alias Chained1 = Inter12 & C;
      alias Chained2 = C & (D2 & D1);
      model Source { req: string; link1: V1; link2: V2; c1: Chained1; c2: Chained2; }
    `);
    expectDiagnostics(badDiags, [
      { code: "incompatible-indexer", message: /Type 'int32' is not assignable to type 'Source'/ },
      { code: "incompatible-indexer", message: /Type 'int32' is not assignable to type 'Source'/ },
    ]);
  });

  it("rejects pending record spreads into arrays without replacing the array indexer", async () => {
    for (const kind of ["is", "extends"]) {
      const [{ Child }, diagnostics] = await Tester.compileAndDiagnose(t.code`
        model Source { link: Derived; child: Child; }
        model Base { ...Record<unknown>; }
        model Derived extends Base { ...Record<Source>; }
        model ${t.model("Child")} ${kind} Array<Source> { ...Derived; }
      `);
      expectDiagnostics(diagnostics, { code: "no-array-properties" });
      strictEqual((Child.indexer ?? Child.baseModel?.indexer)?.key.name, "integer");
    }
  });

  it("allows recursive self-referential Record spread in derived model", async () => {
    const { B } = await Tester.compile(t.code`
      model A {
        ...Record<A>;
      }
      model ${t.model("B")} extends A {
        ...Record<B>;
      }
    `);
    ok(isRecordModelType(B));
    strictEqual(B.indexer?.value, B);
  });

  it("validates recursive Record spread with required property on target regardless of declaration order", async () => {
    for (const body of ["z: string; ...Record<B | string>;", "...Record<B | string>; z: string;"]) {
      const diagnostics = await Tester.diagnose(`
        model Target {
          z: string;
        }
        model A {
          ...Record<Target | string>;
        }
        model B extends A {
          ${body}
        }
      `);
      expectDiagnosticEmpty(diagnostics);
    }
  });

  it("does not reject valid recursive Record spread when sibling spread is incompatible", async () => {
    for (const body of [
      "...Record<B>; ~~~...Record<int32>~~~;",
      "~~~...Record<int32>~~~; ...Record<B>;",
    ]) {
      const { source, pos, end } = extractSquiggles(`
        model A {
          ...Record<A>;
        }
        model B extends A {
          ${body}
        }
      `);
      const diagnostics = await Tester.diagnose(source);
      expectDiagnostics(diagnostics, {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'A'",
        pos,
        end,
      });
    }
  });

  it("rejects combined recursive Record spread when sibling spread makes model unassignable to parent", async () => {
    for (const body of [
      "~~~...Record<Derived>~~~; ...Record<string>;",
      "...Record<string>; ~~~...Record<Derived>~~~;",
    ]) {
      const { source, pos, end } = extractSquiggles(`
        model Leaf {
          ...Record<Leaf>;
        }
        model Base {
          ...Record<Leaf | string>;
        }
        model Derived extends Base {
          ${body}
        }
      `);
      const diagnostics = await Tester.diagnose(source);
      expectDiagnostics(diagnostics, {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'Derived' is not assignable to type 'Leaf | string'",
        pos,
        end,
      });
    }
  });

  it("allows combined recursive Record spread when parent accepts union", async () => {
    for (const body of [
      "...Record<Derived>; ...Record<string>;",
      "...Record<string>; ...Record<Derived>;",
      "...Record<Derived | string>;",
    ]) {
      const { Base, Derived, program } = await Tester.compile(t.code`
        model ${t.model("Base")} {
          ...Record<Base | string>;
        }
        model ${t.model("Derived")} extends Base {
          ${body}
        }
      `);
      ok(isRecordModelType(Derived));
      strictEqual(Derived.indexer?.value.kind, "Union");
      ok(
        program.checker.isTypeAssignableTo(Derived.indexer!.value, Base.indexer!.value, Derived)[0],
      );
    }
  });

  it("validates three spread contributions with recursive, compatible, and incompatible spreads", async () => {
    for (const body of [
      "...Record<Derived>; ...Record<string>; ...Record<int32>;",
      "...Record<int32>; ...Record<string>; ...Record<Derived>;",
      "...Record<Derived>; ...Record<int32>; ...Record<string>;",
      "...Record<string>; ...Record<Derived>; ...Record<int32>;",
      "...Record<string>; ...Record<int32>; ...Record<Derived>;",
      "...Record<int32>; ...Record<Derived>; ...Record<string>;",
    ]) {
      const [{ Derived }, diagnostics] = await Tester.compileAndDiagnose(t.code`
        model Leaf {
          ...Record<Leaf>;
        }
        model Base {
          ...Record<Leaf | string>;
        }
        model ${t.model("Derived")} extends Base {
          ${body}
        }
      `);
      strictEqual(diagnostics.length, 2);
      ok(diagnostics.every((d) => d.code === "incompatible-indexer"));
      ok(diagnostics.some((d) => d.message.includes("Type 'int32' is not assignable")));
      ok(diagnostics.some((d) => d.message.includes("Type 'Derived' is not assignable")));
      strictEqual(Derived.indexer?.value.kind, "Scalar");
      strictEqual(Derived.indexer.value.name, "string");
    }
  });

  it("preserves compatible recursive union spreads when an incompatible sibling spread is present", async () => {
    const spreads = ["...Record<Derived>;", "...Record<string>;", "~~~...Record<int32>~~~;"];
    const permutations = [
      [0, 1, 2],
      [0, 2, 1],
      [1, 0, 2],
      [1, 2, 0],
      [2, 0, 1],
      [2, 1, 0],
    ];
    for (const perm of permutations) {
      const body = perm.map((i) => spreads[i]).join(" ");
      const { source, pos, end } = extractSquiggles(`
        model Base {
          ...Record<Base | string>;
        }
        model Derived extends Base {
          ${body}
        }
        model Sub extends Derived {
          x: Derived;
        }
      `);
      const diagnostics = await Tester.diagnose(source);
      expectDiagnostics(diagnostics, {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'Base | string'",
        pos,
        end,
      });
    }

    for (const perm of permutations) {
      const rawSpreads = ["...Record<Derived>;", "...Record<string>;", "...Record<int32>;"];
      const body = perm.map((i) => rawSpreads[i]).join(" ");
      const [{ Base, Derived, program }] = await Tester.compileAndDiagnose(t.code`
        model ${t.model("Base")} {
          ...Record<Base | string>;
        }
        model ${t.model("Derived")} extends Base {
          ${body}
        }
        model Sub extends Derived {
          x: Derived;
        }
      `);
      strictEqual(Derived.indexer?.value.kind, "Union");
      const variantTypes = [...Derived.indexer.value.variants.values()].map((v) => v.type);
      strictEqual(variantTypes.length, 2);
      ok(variantTypes.includes(Derived));
      ok(variantTypes.some((v) => v.kind === "Scalar" && v.name === "string"));
      ok(
        program.checker.isTypeAssignableTo(Derived.indexer.value, Base.indexer!.value, Derived)[0],
      );
    }
  });

  it("validates derived Record spread when base model references derived model across declaration and member orders", async () => {
    const declAFirst = (aBody: string, bBody: string) => `
      model A { ${aBody} }
      model B extends A { ${bBody} }
    `;
    const declBFirst = (aBody: string, bBody: string) => `
      model B extends A { ${bBody} }
      model A { ${aBody} }
    `;
    for (const mkCode of [declAFirst, declBFirst]) {
      for (const aBody of ["...Record<string>; b: B;", "b: B; ...Record<string>;"]) {
        const { source, pos, end } = extractSquiggles(mkCode(aBody, "~~~...Record<int32>~~~;"));
        const diagnostics = await Tester.diagnose(source);
        expectDiagnostics(diagnostics, {
          code: "incompatible-indexer",
          message:
            "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
          pos,
          end,
        });

        const validDiags = await Tester.diagnose(mkCode(aBody, '...Record<"ok">;'));
        expectDiagnosticEmpty(validDiags);
      }
    }

    const [{ B }, narrowedDiags] = await Tester.compileAndDiagnose(t.code`
      model A { ...Record<string>; b: B; }
      model ${t.model("B")} extends A { ...Record<"ok">; }
    `);
    expectDiagnosticEmpty(narrowedDiags);
    strictEqual(B.indexer?.value.kind, "String");
    strictEqual(B.indexer.value.value, "ok");

    // Downstream error recovery and genuine property check
    const [{ B: B2 }, downstreamValidDiags] = await Tester.compileAndDiagnose(t.code`
      model A { ...Record<string>; b: B; }
      model ${t.model("B")} extends A { ...Record<int32>; }
      model C extends B { x: "hello"; }
    `);
    strictEqual(B2.indexer, undefined);
    expectDiagnostics(downstreamValidDiags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
    });

    const downstreamInvalidDiags = await Tester.diagnose(`
      model A { ...Record<string>; b: B; }
      model B extends A { ...Record<int32>; }
      model C extends B { x: int32; }
    `);
    expectDiagnostics(downstreamInvalidDiags, [
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'string'",
      },
    ]);

    // Unfinished intermediate base must take precedence over finished grandparent
    const nestedDiags = await Tester.diagnose(`
      model GrandBase { ...Record<string | B>; }
      model Base extends GrandBase { b: B; ...Record<"ok">; }
      model B extends Base { ...Record<string>; }
    `);
    expectDiagnostics(nestedDiags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'string' is not assignable to type '\"ok\"'",
    });
  });

  it("validates derived Record spread when referenced source or target model is mutually recursive", async () => {
    for (const sourceProps of ["link: Derived; name: string;", "name: string; link: Derived;"]) {
      const [{ Derived, Source }, diags] = await Tester.compileAndDiagnose(t.code`
        model Expected { name: string; }
        model ${t.model("Source")} { ${sourceProps} }
        model Base { ...Record<Expected>; }
        model ${t.model("Derived")} extends Base { ...Record<Source>; }
      `);
      expectDiagnosticEmpty(diags);
      strictEqual(Derived.indexer?.value, Source);
    }

    const mismatchDiags = await Tester.diagnose(`
      model Expected { name: string; }
      model Source { link: Derived; name: int32; }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
    `);
    expectDiagnostics(mismatchDiags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'Source' is not assignable to type 'Expected'\n  Types of property 'name' are incompatible\n    Type 'int32' is not assignable to type 'string'",
    });

    for (const expectedProps of ["link: Derived; name: string;", "name: string; link: Derived;"]) {
      const { source, pos, end } = extractSquiggles(`
        model Expected { ${expectedProps} }
        model Source { link: Derived; }
        model Base { ...Record<Expected>; }
        model Derived extends Base { ~~~...Record<Source>~~~; }
      `);
      const diags = await Tester.diagnose(source);
      expectDiagnostics(diags, {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'Source' is not assignable to type 'Expected'\n  Property 'name' is missing on type 'Source' but required in 'Expected'",
        pos,
        end,
      });

      const emptySourceDiags = await Tester.diagnose(`
        model Expected { ${expectedProps} }
        model Source {}
        model Base { ...Record<Expected>; }
        model Derived extends Base { ...Record<Source>; }
      `);
      expectDiagnostics(emptySourceDiags, {
        code: "incompatible-indexer",
        message: /Property '(link|name)' is missing on type 'Source' but required in 'Expected'/,
      });
    }
  });

  it("propagates pending narrowed or recursive indexers to model is and spread consumers", async () => {
    const [{ B: BCopy, Copy: Copy1 }, copyDiags] = await Tester.compileAndDiagnose(t.code`
      model A {
        ...Record<string>;
        b: B;
        copy: Copy;
      }
      model ${t.model("B")} extends A {
        ...Record<"ok">;
      }
      model ${t.model("Copy")} is B {}
      model Downstream extends Copy {
        valid: "ok";
        invalid: "other";
      }
    `);
    strictEqual(BCopy.indexer?.value.kind, "String");
    strictEqual(Copy1.indexer?.value, BCopy.indexer?.value);
    expectDiagnostics(copyDiags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type '\"other\"' is not assignable to type '\"ok\"'",
    });

    const [{ B: BSpread, Spread: Spread1 }, spreadDiags] = await Tester.compileAndDiagnose(t.code`
      model A {
        ...Record<string>;
        b: B;
        s: Spread;
      }
      model ${t.model("B")} extends A {
        ...Record<"ok">;
      }
      model ${t.model("Spread")} {
        ...B;
      }
      model Downstream extends Spread {
        valid: "ok";
        invalid: "other";
      }
    `);
    strictEqual(BSpread.indexer?.value.kind, "String");
    strictEqual(Spread1.indexer?.value, BSpread.indexer?.value);
    expectDiagnostics(spreadDiags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type '\"other\"' is not assignable to type '\"ok\"'",
    });

    const [{ Source, Derived, Copy: Copy2, Spread: Spread2 }, refDiags] =
      await Tester.compileAndDiagnose(t.code`
        model Expected { name: string; }
        model ${t.model("Source")} {
          link: Derived;
          copy: Copy;
          s: Spread;
          name: string;
        }
        model Base { ...Record<Expected>; }
        model ${t.model("Derived")} extends Base { ...Record<Source>; }
        model ${t.model("Copy")} is Derived {}
        model ${t.model("Spread")} { ...Derived; }
      `);
    expectDiagnosticEmpty(refDiags);
    strictEqual(Derived.indexer?.value, Source);
    strictEqual(Copy2.indexer?.value, Source);
    strictEqual(Spread2.indexer?.value, Source);
  });

  it("validates downstream models reached through unfinished referenced models against final pending indexer", async () => {
    const {
      source: propSrc,
      pos: propPos,
      end: propEnd,
    } = extractSquiggles(`
      model Expected { name: string; }
      model Source {
        link: Derived;
        sub: Sub;
        name: string;
      }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
      model Sub extends Derived {
        x: ~~~Expected~~~;
      }
    `);
    const propDiags = await Tester.diagnose(propSrc);
    expectDiagnostics(propDiags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'Expected' is not assignable to type 'Source'\n  Property 'link' is missing on type 'Expected' but required in 'Source'",
      pos: propPos,
      end: propEnd,
    });

    const validPropDiags = await Tester.diagnose(`
      model Expected { name: string; }
      model Source {
        link: Derived;
        sub: Sub;
        name: string;
      }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
      model Sub extends Derived {
        x: Source;
      }
    `);
    expectDiagnosticEmpty(validPropDiags);

    const {
      source: spreadSrc,
      pos: spreadPos,
      end: spreadEnd,
    } = extractSquiggles(`
      model Expected { name: string; }
      model Source {
        link: Derived;
        sub: Sub;
        name: string;
      }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
      model Sub extends Derived {
        ~~~...Record<Expected>~~~;
      }
    `);
    const spreadDiags = await Tester.diagnose(spreadSrc);
    expectDiagnostics(spreadDiags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'Expected' is not assignable to type 'Source'\n  Property 'link' is missing on type 'Expected' but required in 'Source'",
      pos: spreadPos,
      end: spreadEnd,
    });

    const validSpreadDiags = await Tester.diagnose(`
      model Expected { name: string; }
      model Source {
        link: Derived;
        sub: Sub;
        name: string;
      }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
      model Sub extends Derived {
        ...Record<Source>;
      }
    `);
    expectDiagnosticEmpty(validSpreadDiags);
  });

  it("propagates existing but pending indexers to model is and spread consumers", async () => {
    const [{ Source, Derived, Mid, ViaIs, ViaSpread }, diags] =
      await Tester.compileAndDiagnose(t.code`
        model Expected { name: string; }
        model ${t.model("Source")} {
          link: Derived;
          viaIs: ViaIs;
          viaSpread: ViaSpread;
          name: string;
        }
        model Base { ...Record<Expected>; }
        model ${t.model("Derived")} extends Base { ...Record<Source>; }
        model Original { ...Record<string>; }
        model ${t.model("Mid")} is Original { ...Derived; }
        model ${t.model("ViaIs")} is Mid {}
        model ${t.model("ViaSpread")} { ...Mid; }
      `);
    expectDiagnosticEmpty(diags);
    strictEqual(Derived.indexer?.value, Source);
    strictEqual(Mid.indexer?.value, Source);
    strictEqual(ViaIs.indexer?.value, Source);
    strictEqual(ViaSpread.indexer?.value, Source);
  });

  it("validates spreads and properties whose referenced indexer value models have pending indexers", async () => {
    const [{ Child: B1Child }, b1Diags] = await Tester.compileAndDiagnose(t.code`
      model Expected { name: string; }
      model Source { link: Derived; child: Child; name: string; }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
      model Empty {}
      model Holder { ...Record<Derived>; }
      model ${t.model("Child")} extends Holder { ...Record<Empty>; }
    `);
    expectDiagnostics(b1Diags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'Empty' is not assignable to type 'Derived'\n  Index signature for type 'string' is missing in type 'Empty'.",
    });
    strictEqual(B1Child.indexer, undefined);

    const [{ Derived: B2Derived, Child: B2Child }, b2Diags] =
      await Tester.compileAndDiagnose(t.code`
        model Expected { name: string; }
        model Source { link: Derived; child: Child; name: string; }
        model Base { ...Record<Expected>; }
        model ${t.model("Derived")} extends Base { ...Record<Source>; }
        model Holder { ...Record<Base>; }
        model ${t.model("Child")} extends Holder { ...Record<Derived>; }
      `);
    expectDiagnosticEmpty(b2Diags);
    strictEqual(B2Child.indexer?.value, B2Derived);

    const b3Diags = await Tester.diagnose(`
      model Expected { name: string; }
      model Source { link: Derived; child: Child; name: string; }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
      model Empty {}
      model Holder { ...Record<Derived>; }
      model Child extends Holder { x: Empty; }
    `);
    expectDiagnostics(b3Diags, {
      code: "incompatible-indexer",
      message:
        "Property is incompatible with indexer:\n  Type 'Empty' is not assignable to type 'Derived'\n  Index signature for type 'string' is missing in type 'Empty'.",
    });

    const b4Diags = await Tester.diagnose(`
      model Expected { name: string; }
      model Source { link: Derived; child: Child; name: string; }
      model Base { ...Record<Expected>; }
      model Derived extends Base { ...Record<Source>; }
      model Holder { ...Record<Base>; }
      model Child extends Holder { x: Derived; }
    `);
    expectDiagnosticEmpty(b4Diags);
  });

  it("validates pending indexer relations and consumers regardless of callback registration order", async () => {
    for (const first of ["link", "child"] as const) {
      const members =
        first === "link" ? "link: Derived; child: Child;" : "child: Child; link: Derived;";
      for (const form of ["spread", "property"] as const) {
        const body = form === "spread" ? "...Record<Source>;" : "x: Source;";
        const [{ Source, Derived, Child, Target, program }, validDiags] =
          await Tester.compileAndDiagnose(t.code`
            model Expected { name: string; }
            model ${t.model("Source")} { ${members} name: string; }
            model Base { ...Record<Expected>; }
            model ${t.model("Derived")} extends Base { ...Record<Source>; }
            model ${t.model("Target")} { link: Base; }
            model Holder { ...Record<Target>; }
            model ${t.model("Child")} extends Holder { ${body} }
          `);
        strictEqual(Derived.indexer?.value, Source);
        ok(program.checker.isTypeAssignableTo(Source, Target, Child)[0]);
        expectDiagnosticEmpty(validDiags);
        if (form === "spread") {
          strictEqual(Child.indexer?.value, Source);
        }

        const invalidBody = form === "spread" ? "...Record<Candidate>;" : "x: Candidate;";
        const [{ Source: S2, Derived: D2, Child: C2, Candidate, program: p2 }, invalidDiags] =
          await Tester.compileAndDiagnose(t.code`
            model Expected { name: string; }
            model ${t.model("Source")} { ${members} name: string; }
            model Base { ...Record<Expected>; }
            model ${t.model("Derived")} extends Base { ...Record<Source>; }
            model Empty {}
            model ${t.model("Candidate")} { link: Empty; child: Child; name: string; }
            model Holder { ...Record<Source>; }
            model ${t.model("Child")} extends Holder { ${invalidBody} }
          `);
        strictEqual(D2.indexer?.value, S2);
        strictEqual(p2.checker.isTypeAssignableTo(Candidate, S2, C2)[0], false);
        expectDiagnostics(invalidDiags, { code: "incompatible-indexer" });
        if (form === "spread") {
          strictEqual(C2.indexer, undefined);
        }
      }
    }

    for (const first of ["link", "gate"] as const) {
      const members =
        first === "link" ? "link: Derived; gate: Gate;" : "gate: Gate; link: Derived;";
      const [{ Source, Derived, Copy, Spread }, gateDiags] = await Tester.compileAndDiagnose(t.code`
        model Expected { name: string; }
        model ${t.model("Source")} { ${members} name: string; }
        model Gate { ...Source; c: Copy; s: Spread; }
        model Base { ...Record<Expected>; }
        model ${t.model("Derived")} extends Base { ...Record<Source>; }
        model ${t.model("Copy")} is Derived {}
        model ${t.model("Spread")} { ...Derived; }
      `);
      expectDiagnosticEmpty(gateDiags);
      strictEqual(Derived.indexer?.value, Source);
      strictEqual(Copy.indexer?.value, Source);
      strictEqual(Spread.indexer?.value, Source);
    }
  });

  it("validates source unions, tuples, and extra properties against unfinished models in both member orders", async () => {
    for (const order of ["child first", "name first"] as const) {
      const members =
        order === "child first" ? "child: Child; name: string;" : "name: string; child: Child;";
      for (const form of ["spread", "property"] as const) {
        const spread = form === "spread";

        const [{ Source, Expected, Child: UnionChild, program: p1 }, unionDiags] =
          await Tester.compileAndDiagnose(t.code`
            model ${t.model("Expected")} { name: string; }
            model ${t.model("Source")} { ${members} }
            model Holder { ...Record<Expected>; }
            model ${t.model("Child")} extends Holder { ${spread ? "...Record<Source | Expected>;" : "x: Source | Expected;"} }
          `);
        ok(p1.checker.isTypeAssignableTo(Source, Expected, UnionChild)[0]);
        expectDiagnosticEmpty(unionDiags);
        const unionVal = spread ? UnionChild.indexer?.value : UnionChild.properties.get("x")?.type;
        strictEqual(unionVal?.kind, "Union");

        const {
          source: badSrc,
          pos: badPos,
          end: badEnd,
        } = extractSquiggles(`
          model Source { ${members} }
          model Wrapper { nested: Source; }
          model Empty {}
          model Bad { nested: Empty; }
          model Holder { ...Record<Wrapper>; }
          model Child extends Holder { ${spread ? "~~~...Record<Bad | Wrapper>~~~;" : "x: ~~~Bad | Wrapper~~~;"} }
        `);
        const badDiags = await Tester.diagnose(badSrc);
        expectDiagnostics(badDiags, {
          code: "incompatible-indexer",
          pos: badPos,
          end: badEnd,
        });

        const [{ Source: TupleSrc, Child: TupleChild }, tupleDiags] =
          await Tester.compileAndDiagnose(t.code`
            model Expected { name: string; }
            model ${t.model("Source")} { ${members} }
            model Holder { ...Record<Expected[]>; }
            model ${t.model("Child")} extends Holder { ${spread ? "...Record<[Source]>;" : "x: [Source];"} }
          `);
        expectDiagnosticEmpty(tupleDiags);
        const tupleVal = spread ? TupleChild.indexer?.value : TupleChild.properties.get("x")?.type;
        strictEqual(tupleVal?.kind, "Tuple");
        ok(tupleVal.values[0] === TupleSrc);

        const [{ Payload, Child: ExtraChild }, extraDiags] = await Tester.compileAndDiagnose(t.code`
          model Expected { name: string; }
          model Source { ${members} }
          model ${t.model("Payload")} { extra: Source; ...Record<Expected>; }
          model Bag { ...Record<Expected>; }
          model Holder { ...Record<Bag>; }
          model ${t.model("Child")} extends Holder { ${spread ? "...Record<Payload>;" : "x: Payload;"} }
        `);
        expectDiagnosticEmpty(extraDiags);
        const extraVal = spread ? ExtraChild.indexer?.value : ExtraChild.properties.get("x")?.type;
        strictEqual(extraVal, Payload);
      }
    }
  });

  it("checks deferred properties against the inherited or copied indexer when a local spread replaces it", async () => {
    for (const mode of ["extends", "is"] as const) {
      const copy = mode === "is";
      const original = copy ? "Narrow" : "Expected";
      const replacement = copy ? "Expected" : "Narrow";
      for (const first of ["Source", "Child"] as const) {
        for (const spreadField of [false, true]) {
          for (const localFirst of [false, true]) {
            const rawField = spreadField ? "~~~...Fields~~~;" : "x: ~~~Source~~~;";
            const field = copy ? rawField : spreadField ? "...Fields;" : "x: Source;";
            const local = `...Record<${replacement}>;`;
            const body = localFirst ? `${local} ${field}` : `${field} ${local}`;
            const template =
              first === "Source"
                ? `
                  model Expected { name: string; }
                  model Source { name: string; child: Child; }
                  model Narrow { name: string; extra: string; }
                  model Holder { ...Record<${original}>; }
                  model Fields { x: Source; }
                  model Child ${mode} Holder { ${body} }
                `
                : `
                  model Expected { name: string; }
                  model Child ${mode} Holder { ${body} }
                  model Narrow { name: string; extra: string; }
                  model Holder { ...Record<${original}>; }
                  model Fields { x: Source; }
                  model Source { name: string; child: Child; }
                `;
            const { source, pos, end } = copy
              ? extractSquiggles(template)
              : { source: template, pos: 0, end: 0 };
            const [{ program }, diagnostics] = await Tester.compileAndDiagnose(source);
            const Child = program.resolveTypeReference("Child")[0] as Model;
            const Source = program.resolveTypeReference("Source")[0] as Model;
            const Narrow = program.resolveTypeReference("Narrow")[0] as Model;
            const Expected = program.resolveTypeReference("Expected")[0] as Model;
            strictEqual(Child.properties.get("x")?.type, Source);
            strictEqual(program.checker.isTypeAssignableTo(Source, Expected, Child)[0], true);
            strictEqual(program.checker.isTypeAssignableTo(Source, Narrow, Child)[0], false);
            strictEqual(Child.indexer?.value, copy ? Expected : Narrow);
            if (copy) {
              expectDiagnostics(diagnostics, {
                code: "incompatible-indexer",
                message: /Type 'Source' is not assignable to type 'Narrow'/,
                pos,
                end,
              });
            } else {
              expectDiagnosticEmpty(diagnostics);
            }
          }
        }
      }
    }

    const [{ Child: CopiedChild, Narrow: CopiedNarrow }, copiedDiags] =
      await Tester.compileAndDiagnose(t.code`
        model Expected { name: string; }
        model ${t.model("Narrow")} { name: string; extra: string; }
        model Source { name: string; child: Child; }
        model Base { ...Record<Expected>; }
        model Mid extends Base { m: Expected; }
        model ${t.model("Child")} is Mid { x: Source; ...Record<Narrow>; }
      `);
    expectDiagnosticEmpty(copiedDiags);
    strictEqual(CopiedChild.indexer?.value, CopiedNarrow);

    const [{ Child: RecoveredChild }, recoveryDiags] = await Tester.compileAndDiagnose(t.code`
      model Expected { name: string; }
      model Bad { other: int32; }
      model Source { name: string; child: Child; }
      model Base { ...Record<Expected>; }
      model ${t.model("Child")} extends Base { x: Source; ...Record<Bad>; }
    `);
    expectDiagnostics(recoveryDiags, {
      code: "incompatible-indexer",
      message: /Type 'Bad' is not assignable to type 'Expected'/,
    });
    strictEqual(RecoveredChild.indexer, undefined);
  });

  it("checks inherited intersection properties once against other operand indexers", async () => {
    const { source, pos, end } = extractSquiggles(`
      model Val {}
      model Base { x: int32; }
      model A extends Base { ...Record<Val>; }
      model B extends Base { ...Record<Val>; }
      alias Result = ~~~A & B~~~;
    `);
    expectDiagnostics(await Tester.diagnose(source), [
      { code: "intersect-duplicate-property", pos, end },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'Val'",
        pos,
        end,
      },
    ]);

    for (const [expr, expectedTarget] of [
      ["A & B", "V2"],
      ["B & A", "V1"],
    ] as const) {
      const diags = await Tester.diagnose(`
        model V1 { a: string; }
        model V2 { b: boolean; }
        model Base { x: int32; }
        model A extends Base { ...Record<V1>; }
        model B extends Base { ...Record<V2>; }
        alias Result = ${expr};
      `);
      expectDiagnostics(diags, [
        { code: "intersect-duplicate-property" },
        {
          code: "incompatible-indexer",
          message: `Property is incompatible with indexer:\n  Type 'int32' is not assignable to type '${expectedTarget}'`,
        },
      ]);
    }

    const distinctPropsDiags = await Tester.diagnose(`
      model V1 { a: string; }
      model V2 { b: boolean; }
      model A { x: int32; }
      model B { x: boolean; ...Record<V2>; }
      model C { ...Record<V1>; }
      alias Result = A & B & C;
    `);
    expectDiagnostics(distinctPropsDiags, [
      { code: "intersect-duplicate-property" },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'V2'",
      },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'V1'",
      },
    ]);

    const multiIndexerDiags = await Tester.diagnose(`
      model V1 { a: string; }
      model V2 { b: boolean; }
      model Base { x: int32; }
      model A extends Base {}
      model B extends Base { ...Record<V1>; }
      model C extends Base { ...Record<V2>; }
      alias Result = A & B & C;
    `);
    expectDiagnostics(multiIndexerDiags, [
      { code: "intersect-duplicate-property" },
      { code: "intersect-duplicate-property" },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'V1'",
      },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'V2'",
      },
    ]);
  });

  it("checks inherited intersection properties once when an operand indexer is pending", async () => {
    const diags = await Tester.diagnose(`
      model Expected { name: string; }
      model Mid { name: string; link: Result; }
      model BaseMid { ...Record<Expected>; }
      model Holder extends BaseMid { ...Record<Mid>; }
      model Base { x: int32; }
      model A extends Base { ...Holder; }
      model B extends Base { ...Holder; }
      alias Result = A & B;
    `);
    expectDiagnostics(diags, [
      { code: "intersect-duplicate-property" },
      { code: "intersect-duplicate-property" },
      { code: "intersect-duplicate-property" },
      {
        code: "incompatible-indexer",
        message:
          "Property is incompatible with indexer:\n  Type 'int32' is not assignable to type 'Mid'",
      },
    ]);
  });
});

describe("property circular references", () => {
  it("emit diagnostics if property reference itself", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { a: A.a }
        `);
    expectDiagnostics(diagnostics, {
      code: "circular-prop",
      message: "Property 'a' recursively references itself.",
    });
  });

  it("emit diagnostics if property reference itself via another prop", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { a: B.a }
        model B { a: A.a }
        `);
    expectDiagnostics(diagnostics, {
      code: "circular-prop",
      message: "Property 'a' recursively references itself.",
    });
  });

  it("emit diagnostics if property reference itself via alias", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { a: B.a }
        model B { a: C }
        alias C = A.a;
        `);
    expectDiagnostics(diagnostics, {
      code: "circular-prop",
      message: "Property 'a' recursively references itself.",
    });
  });

  it("allow cross-model member access without circular error", async () => {
    const diagnostics = await Tester.diagnose(`
        model A { a: B; }
        model B { a: A.a; }
      `);
    expectDiagnosticEmpty(diagnostics);
  });
});
