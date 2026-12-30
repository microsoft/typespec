import { deepStrictEqual, ok, strictEqual } from "assert";
import { describe, it } from "vitest";
import type { StringLiteral, Type } from "../../src/core/types.js";
import { listServices } from "../../src/index.js";
import { expectDiagnosticEmpty, expectDiagnostics, mockFile, t } from "../../src/testing/index.js";
import { Tester } from "../tester.js";

it("run decorator without arguments", async () => {
  let blueThing: Type | undefined;

  const { Foo } = await Tester.files({
    "test.js": mockFile.js({
      $blue(_: any, t: Type) {
        blueThing = t;
      },
    }),
  }).import("./test.js").compile(t.code`
      model ${t.model("Foo")} { };

      @@blue(Foo);
    `);
  strictEqual(Foo, blueThing);
});

it("run decorator with arguments", async () => {
  let customName: string | undefined;

  await Tester.files({
    "test.js": mockFile.js({
      $customName(_: any, t: Type, n: StringLiteral) {
        customName = n.value;
      },
    }),
  }).import("./test.js").compile(`
      model Foo { };

      @@customName(Foo, "FooCustom");
    `);
  strictEqual(customName, "FooCustom");
});

describe("declaration scope", () => {
  it("can be defined at the root of document", async () => {
    let blueThing: Type | undefined;

    const { Foo } = await Tester.files({
      "test.js": mockFile.js({
        $blue(_: any, t: Type) {
          blueThing = t;
        },
      }),
    }).import("./test.js").compile(t.code`
        model ${t.model("Foo")} { };

        @@blue(Foo);
      `);
    strictEqual(Foo, blueThing);
  });

  it("can be defined in blockless namespace", async () => {
    let blueThing: Type | undefined;

    const { Foo } = await Tester.files({
      "test.js": mockFile.js({
        $blue(_: any, t: Type) {
          blueThing = t;
        },
      }),
    }).import("./test.js").compile(t.code`
        namespace MyLibrary;

        model ${t.model("Foo")} { };

        @@blue(Foo);
      `);
    strictEqual(Foo, blueThing);
  });

  it("can be defined in namespace", async () => {
    let blueThing: Type | undefined;

    const { Foo } = await Tester.files({
      "test.js": mockFile.js({
        $blue(_: any, t: Type) {
          blueThing = t;
        },
      }),
    }).import("./test.js").compile(t.code`
        namespace MyLibrary {
          model ${t.model("Foo")} { };

          @@blue(Foo);
        }
      `);
    strictEqual(Foo, blueThing);
  });

  // Regression for https://github.com/microsoft/typespec/issues/2600
  it("alias of instantiated template doesn't interfere with augment decorators", async () => {
    // Here we could have add an issue where `Foo` would have been checked before the `@@blue` augment decorator could be run
    // As we resolve the member symbols and meta types early,
    // alias `FactoryString` would have checked the template instance `Factory<string>`
    // which would then have checked `Foo` and then `@@blue` wouldn't have been run
    let blueThing: Type | undefined;

    const { Foo } = await Tester.files({
      "test.js": mockFile.js({
        $blue(_: any, t: Type) {
          blueThing = t;
        },
      }),
    }).import("./test.js").compile(t.code`
        model ${t.model("Foo")} {};

        interface Factory<T> {
          op Action(): Foo;
        }

        alias FactoryString = Factory<string>;

        op test is FactoryString.Action;

        @@doc(Foo, "This doc");
        @@blue(Foo);
      `);
    strictEqual(Foo, blueThing);
  });

  it("augment decorator on model with late-bound members doesn't prevent member access", async () => {
    let decorated = false;
    const { MyModel } = await Tester.files({
      "dec.js": mockFile.js({
        $mark(_: any, _t: any) {
          decorated = true;
        },
      }),
    }).import("./dec.js").compile(t.code`
        model Template<T> {...T}
        model ${t.model("MyModel")} is Template<{y: string}> {}
        @@mark(MyModel);
        model Ref { prop: MyModel.y }
      `);
    ok(decorated, "augment decorator should have run");
    ok(MyModel.properties.has("y"), "MyModel should have property y");
  });

  it("does not change service interface order when augmenting a qualified operation target", async () => {
    const { program } = await Tester.files({
      "source.tsp": `
        @service
        namespace Demo;

        interface Alpha {
          a(): void;
        }

        interface Beta {
          b(): void;
        }

        interface Gamma {
          c(): void;
        }
      `,
    }).compile(`
      import "./source.tsp";
      @@doc(Demo.Gamma.c, "doc");
    `);

    const service = listServices(program)[0]?.type;
    ok(service, "Expected a service to be defined");
    deepStrictEqual(Array.from(service.interfaces.keys()), ["Alpha", "Beta", "Gamma"]);
  });
});

describe("cannot augment expressions", () => {
  it("model expressions", async () => {
    const diagnostics = await Tester.diagnose(`
      alias A = { some: string};
      @@doc(A, "This doc");
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot augment model expressions.",
    });
  });

  it("union expressions", async () => {
    const diagnostics = await Tester.diagnose(`
      alias A = string | int32;
      @@doc(A, "This doc");
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot augment union expressions.",
    });
  });
});

describe("augment types", () => {
  async function expectTarget(code: string, reference: string) {
    let customName: string | undefined;
    let runOnTarget: Type | undefined;

    const [result, diagnostics] = await Tester.files({
      "test.js": mockFile.js({
        $customName(_: any, t: Type, n: StringLiteral) {
          runOnTarget = t;
          customName = n.value;
        },
      }),
    }).import("./test.js").compileAndDiagnose(`
        ${code}

        @@customName(${reference}, "FooCustom");
      `);

    expectDiagnosticEmpty(diagnostics);
    ok(result.target, `Missing element decorated with '@test("target")'`);
    strictEqual(result.target?.entityKind, "Type");
    strictEqual(runOnTarget?.kind, result.target.kind);
    strictEqual(runOnTarget, result.target);
    strictEqual(customName, "FooCustom");
  }

  it("namespace", () => expectTarget(`@test("target") namespace Foo {}`, "Foo"));

  it("applies an augment decorator once after the decorators on merged namespace declarations", async () => {
    const calls: string[] = [];
    const { program } = await Tester.files({
      "test.js": mockFile.js({
        $record(_: any, target: Type, label: StringLiteral) {
          strictEqual(target.kind, "Namespace");
          calls.push(label.value);
        },
      }),
      "other.tsp": `@record("other") namespace Example;`,
    }).import("./test.js").compile(`
      import "./other.tsp";

      @record("main") namespace Example {}
      @@record(Example, "augment");
    `);

    deepStrictEqual(calls.slice(0, -1).sort(), ["main", "other"]);
    strictEqual(calls.at(-1), "augment");
    strictEqual(program.getGlobalNamespaceType().namespaces.get("Example")?.decorators.length, 3);
  });

  it("global namespace", () => expectTarget(`@@test(global, "target");`, "global"));

  it("model", () => expectTarget(`@test("target") model Foo {}`, "Foo"));
  it("model property", () =>
    expectTarget(
      `model Foo { 
          @test("target") name: string
        }`,
      "Foo.name",
    ));
  it("property in alias of model expression", () =>
    expectTarget(
      `alias Foo = { 
          @test("target") name: string
        };`,
      "Foo.name",
    ));
  it("property from spread of alias", () =>
    expectTarget(
      `alias Spread = { 
          @test("target") name: string
        };
       model Foo {
          ...Spread,
       }`,
      "Foo.name",
    ));
  it("property from spread of alias in alias expression", () =>
    expectTarget(
      `alias Spread = { 
          @test("target") name: string
        };
       alias Foo = {
          ...Spread,
       };`,
      "Foo.name",
    ));

  it("property from model is", () =>
    expectTarget(
      `model Base { 
        @test("target") name: string
      };
      model Foo is Base;`,
      "Foo.name",
    ));

  it("property of nested model expression", () =>
    expectTarget(
      `model Foo { 
        nested: {
          @test("target") name: string
        }
      }`,
      "Foo.nested::type.name",
    ));
  it("property of multiple nested model expression", () =>
    expectTarget(
      `model Foo { 
        nested: {
           nestedAgain: {
            @test("target") name: string
          }
        }
      }`,
      "Foo.nested::type.nestedAgain::type.name",
    ));

  it("enum", () => expectTarget(`@test("target") enum Foo { a, b }`, "Foo"));
  it("enum member", () => expectTarget(`enum Foo { @test("target") a, b }`, "Foo.a"));
  it("union", () => expectTarget(`@test("target") union Foo { }`, "Foo"));
  it("union variant", () => expectTarget(`union Foo { @test("target") a: {}, b: {} }`, "Foo.a"));
  it("operation", () => expectTarget(`@test("target") op foo(): string;`, "foo"));
  it("interface", () => expectTarget(`@test("target") interface Foo { }`, "Foo"));
  it("operation in interface", () =>
    expectTarget(`interface Foo { @test("target") list(): void }`, "Foo.list"));
  it("operation parameter", () =>
    expectTarget(`op foo(@test("target") bar: string): string;`, "foo::parameters.bar"));
  it("operation parameter nested model expression", () =>
    expectTarget(
      `op foo(nested: { @test("target") bar: string }): string;`,
      "foo::parameters.nested::type.bar",
    ));

  describe("uninstantiated template", () => {
    it("model", () =>
      expectTarget(
        `
          @test("target") model Foo<T> { testProp: T }

          model Insantiate { foo: Foo<string> }
        `,
        "Foo",
      ));

    it("model property", () =>
      expectTarget(
        `
          model Foo<T> { @test("target") testProp: T }

          model Insantiate { foo: Foo<string> }
        `,
        "Foo.testProp",
      ));

    it("via alias", () =>
      expectTarget(
        `
            @test("target") model Foo<T> { testProp: T }
  
            alias FooAlias<T> = Foo<T>;
  
            model Insantiate { foo: FooAlias<string> }
          `,
        "FooAlias",
      ));
  });
});

describe("emit diagnostic", () => {
  function diagnose(code: string) {
    return Tester.files({
      "test.js": mockFile.js({
        $customName(_: any, t: Type, n: string) {},
      }),
    })
      .import("./test.js")
      .diagnose(code);
  }

  it("if using unknown decorator", async () => {
    const diagnostics = await diagnose(`
       model Foo {}
       @@notDefined(Foo, "A string Foo");
    `);
    expectDiagnostics(diagnostics, {
      code: "invalid-ref",
      message: "Unknown decorator @notDefined",
    });
  });

  it("if target is invalid identifier", async () => {
    const diagnostics = await diagnose(`@@customName(Foo, "A string Foo");`);
    expectDiagnostics(diagnostics, {
      code: "invalid-ref",
      message: "Unknown identifier Foo",
    });
  });

  it("if target is invalid member expression", async () => {
    const diagnostics = await diagnose(`@@customName(Foo.prop, "A string Foo");`);
    expectDiagnostics(diagnostics, {
      code: "invalid-ref",
      message: "Unknown identifier Foo",
    });
  });

  it("if target is missing member", async () => {
    const diagnostics = await diagnose(`model Foo{} @@customName(Foo.prop, "A string Foo");`);
    expectDiagnostics(diagnostics, {
      code: "invalid-ref",
      message: "Model doesn't have member prop",
    });
  });

  it("emit diagnostic if target is instantiated template", async () => {
    const diagnostics = await diagnose(`
      model Foo<T> { prop: T }
      @@customName(Foo<string>, "A string Foo");  
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot reference template instances.",
    });
  });

  it("emit diagnostic if target is instantiated template via alias", async () => {
    const diagnostics = await diagnose(`
      model Foo<T> { prop: T }
      alias StringFoo = Foo<string>;

      @@customName(StringFoo, "A string Foo");  
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot reference template instances.",
    });
  });

  it("emit diagnostic if target is instantiated template member", async () => {
    const diagnostics = await diagnose(`
      interface Foo { test<T>(): T }

      @@customName(Foo.test<string>, "A string Foo");  
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot reference template instances.",
    });
  });

  it("emit diagnostic if target is instantiated template member container", async () => {
    const diagnostics = await diagnose(`
      interface Foo<T> { test(): T }
      alias FooString = Foo<string>;
      @@customName(FooString.test, "A string Foo");  
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot reference template instances.",
    });
  });

  it("emit diagnostic if target is instantiated template via metatype", async () => {
    const diagnostics = await diagnose(`
      model Foo<T> { prop: T }
      op test(): Foo<string>;

      @@customName(test::returnType, "A string Foo");  
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot reference template instances.",
    });
  });

  it("emit diagnostic if target is a template parameter via a template instance member", async () => {
    const diagnostics = await diagnose(`
      model Test<T> { a: T }
      model Foo {}
      model Bar is Test<Foo>;

      @@customName(Bar.a::type, "A string Foo");
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot augment a template parameter.",
    });
  });

  it("emit diagnostic if target is a template parameter via a template declaration member", async () => {
    const diagnostics = await diagnose(`
      model Test<T> { a: T }

      @@customName(Test.a::type, "A string Foo");
    `);
    expectDiagnostics(diagnostics, {
      code: "augment-decorator-target",
      message: "Cannot augment a template parameter.",
    });
  });
});

describe("augment location", () => {
  async function expectAugmentTarget(code: string, extraFiles?: Record<string, string>) {
    let customName: string | undefined;
    let runOnTarget: Type | undefined;

    const { target } = await Tester.files({
      "test.js": mockFile.js({
        $customName(_: any, t: Type, n: StringLiteral) {
          runOnTarget = t;
          customName = n.value;
        },
      }),
      ...extraFiles,
    })
      .import("./test.js")
      .compile(code);
    strictEqual(target?.entityKind, "Type");
    strictEqual(runOnTarget?.kind, target.kind);
    strictEqual(runOnTarget, target);
    strictEqual(customName, "FooCustom");
  }

  it("augment type in another namespace", async () => {
    await expectAugmentTarget(`
        namespace Lib {
          @test("target") model Foo {}
        }

        namespace MyService {
          @@customName(Lib.Foo, "FooCustom");
        }
      `);
  });

  it("augment type in another file checked before", async () => {
    await expectAugmentTarget(
      `
        import "./lib.tsp";
        @@customName(Foo, "FooCustom");
      `,
      { "lib.tsp": `@test("target") model Foo {} ` },
    );
  });

  it("augment type in another file checked after", async () => {
    await expectAugmentTarget(
      `
        import "./lib.tsp";

        @test("target") model Foo {}
      `,
      { "lib.tsp": `@@customName(Foo, "FooCustom"); ` },
    );
  });
});

describe("augment order", () => {
  async function expectAugmentTarget(code: string) {
    let customName: string | undefined;
    let runOnTarget: Type | undefined;

    const { target } = await Tester.files({
      "test.js": mockFile.js({
        $customName(_: any, t: Type, n: StringLiteral) {
          runOnTarget = t;
          customName = n.value;
        },
      }),
    })
      .import("./test.js")
      .compile(code);

    strictEqual(target?.entityKind, "Type");
    strictEqual(runOnTarget?.kind, target.kind);
    strictEqual(runOnTarget, target);
    strictEqual(customName, "FooCustom");
  }

  it("augment decorator should be applied at last", async () => {
    await expectAugmentTarget(`
          @test("target") 
          @customName("Foo")
          model Foo {}
          @@customName(Foo, "FooCustom");
      `);
  });

  it("augment decorator - last win", async () => {
    await expectAugmentTarget(`
          @test("target") 
          @customName("Foo")
          model Foo {}
          @@customName(Foo, "NonCustom");
          @@customName(Foo, "FooCustom");
      `);
  });
});
