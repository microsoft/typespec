import { ok, strictEqual } from "assert";
import { describe, it } from "vitest";
import {
  getDocData,
  getErrorsDocData,
  getReturnsDocData,
  getSourceLocation,
  type DiagnosticTarget,
} from "../../src/index.js";
import { $doc, getDoc, getErrorsDoc, getReturnsDoc } from "../../src/lib/decorators.js";
import { expectDiagnostics, t } from "../../src/testing/index.js";
import { $ } from "../../src/typekit/index.js";
import { Tester } from "../tester.js";

function sourceText(target: DiagnosticTarget | undefined): string {
  ok(target, "Expected a documentation diagnostic target.");
  const location = getSourceLocation(target);
  ok(!location.isSynthetic, "Expected a real source location.");
  return location.file.text.slice(location.pos, location.end).trim();
}

describe("compiler: checker: doc comments", () => {
  const expectedMainDoc = "This is a doc comment.";
  const docComment = `/**
   *  ${expectedMainDoc}
   */`;
  function testMainDoc(name: string, code: string, key = "target") {
    it(name, async () => {
      const result = (await Tester.compile(code)) as any;
      ok(result[key], `Make sure to have /*${key}*/ marker in code.`);

      strictEqual(getDoc(result.program, result[key]), expectedMainDoc);
    });
  }

  describe("main doc apply to", () => {
    testMainDoc(
      "model",
      `${docComment}
      model /*target*/Foo {}`,
    );

    it("templated model", async () => {
      const { Bar, program } = await Tester.compile(t.code`${docComment}
      model Foo<T> {}

      model ${t.model("Bar")} { foo: Foo<string> }`);
      const fooInstance = Bar.properties.get("foo")!.type;
      strictEqual(getDoc(program, fooInstance), expectedMainDoc);
    });

    testMainDoc(
      "model property",
      `
      model Foo {
        ${docComment}
        /*target*/name: string;
      }
    `,
    );

    testMainDoc(
      "scalar",
      `${docComment}
      scalar /*target*/unreal;`,
    );

    testMainDoc(
      "enum",
      `${docComment}
      enum /*target*/Foo {}`,
    );

    testMainDoc(
      "enum memember",
      `
      enum Foo {
        ${docComment}
        /*target*/a,
      }
    `,
    );
    testMainDoc(
      "operation",
      `${docComment}
      op /*target*/foo(): string;`,
    );

    testMainDoc(
      "interface",
      `${docComment}
      interface /*target*/Foo {}`,
    );
  });

  it("using @doc() decorator will override the doc comment", async () => {
    const { Foo, program } = await Tester.compile(t.code`
    
    /**
     * This is a doc comment.
     */
    @doc("This is the actual doc.")
    model ${t.model("Foo")} {}
    `);

    strictEqual(getDoc(program, Foo), "This is the actual doc.");
  });

  it("only the last of several doc comments applies", async () => {
    const { test, program } = await Tester.compile(t.code`
    /**
     * First
     * @param a First a
     * @param b First b
     * @returns First returns
     */
    /**
     * Second
     * @param a Second a
     */
    op ${t.op("test")}(a: string, b: string): string;
    `);

    strictEqual(getDoc(program, test), "Second");
    strictEqual(getDoc(program, test.parameters.properties.get("a")!), "Second a");
    strictEqual(getDoc(program, test.parameters.properties.get("b")!), undefined);
    strictEqual(getReturnsDoc(program, test), undefined);
  });

  describe("override model is comment", () => {
    it("override another doc comment", async () => {
      const { Foo, program } = await Tester.compile(t.code`
    
    /** Base comment */
    model Base {}

    /** Override comment */
    model ${t.model("Foo")} is Base {}
    `);

      strictEqual(getDoc(program, Foo), "Override comment");
    });

    it("override @doc", async () => {
      const { Foo, program } = await Tester.compile(t.code`
    
    @doc("Base comment")
    model Base {}

    /** Override comment */
    model ${t.model("Foo")} is Base {}
    `);

      strictEqual(getDoc(program, Foo), "Override comment");
    });
  });

  describe("override op is comment", () => {
    it("override another doc comment", async () => {
      const { foo, program } = await Tester.compile(t.code`
    
    /** Base comment */
    op base(): void;

    /** Override comment */
    op ${t.op("foo")} is base;
    `);

      strictEqual(getDoc(program, foo), "Override comment");
    });

    it("override @doc", async () => {
      const { foo, program } = await Tester.compile(t.code`
    
    @doc("Base comment")
    op base(): void;

    /** Override comment */
    op ${t.op("foo")} is base;
    `);

      strictEqual(getDoc(program, foo), "Override comment");
    });
  });

  describe("@returns", () => {
    it("set the returnsDoc on an operation", async () => {
      const { test, program } = await Tester.compile(t.code`
      
      /**
       * @returns A string
       */
      op ${t.op("test")}(): string;
      `);

      strictEqual(getReturnsDoc(program, test), "A string");
    });

    it("@returnsDoc decorator override the doc comment", async () => {
      const { test, program } = await Tester.compile(t.code`
      
      /**
       * @returns A string
       */
      @returnsDoc("Another string")
      op ${t.op("test")}(): string;
      `);

      strictEqual(getReturnsDoc(program, test), "Another string");
    });

    it("doc comment on op is override the base comment", async () => {
      const { test, program } = await Tester.compile(t.code`
      
      /**
       * @returns A string
       */
      op base(): string;

      /**
       * @returns Another string
       */
      op ${t.op("test")}(): string;
      `);

      strictEqual(getReturnsDoc(program, test), "Another string");
    });
  });

  describe("@errors", () => {
    it("set the errorsDoc on an operation", async () => {
      const { test, program } = await Tester.compile(t.code`
      
      /**
       * @errors A string
       */
      op ${t.op("test")}(): string;
      `);

      strictEqual(getErrorsDoc(program, test), "A string");
    });

    it("@errorsDoc decorator override the doc comment", async () => {
      const { test, program } = await Tester.compile(t.code`
      
      /**
       * @errors A string
       */
      @errorsDoc("Another string")
      op ${t.op("test")}(): string;
      `);

      strictEqual(getErrorsDoc(program, test), "Another string");
    });

    it("doc comment on op is override the base comment", async () => {
      const { test, program } = await Tester.compile(t.code`
      
      /**
       * @errors A string
       */
      op base(): string;

      /**
       * @errors Another string
       */
      op ${t.op("test")}(): string;
      `);

      strictEqual(getErrorsDoc(program, test), "Another string");
    });
  });
});

describe("@param", () => {
  async function getDocForParam(code: string): Promise<string | undefined> {
    const { target, program } = (await Tester.compile(code)) as any;
    ok(target, `Make sure to have /*target*/ marker in code.`);
    return getDoc(program, target.parameters.properties.get("one")!);
  }

  it("applies doc on param", async () => {
    const doc = await getDocForParam(`
      /**
       * @param one Doc comment
       */
      op /*target*/target(one: string): void;
    `);
    strictEqual(doc, "Doc comment");
  });

  it("@doc on param wins", async () => {
    const doc = await getDocForParam(`
      /**
       * @param one Doc comment
       */
      op /*target*/target(@doc("Explicit") one: string): void;
    `);
    strictEqual(doc, "Explicit");
  });

  it("augment @@doc on param wins", async () => {
    const doc = await getDocForParam(`
      /**
       * @param one Doc comment
       */
      op /*target*/target(one: string): void;

      @@doc(target::parameters.one, "Override");
    `);
    strictEqual(doc, "Override");
  });

  it("carry over with op is", async () => {
    const doc = await getDocForParam(`
      /**
       * @param one Doc comment
       */
      op base(one: string): void;
      
      op /*target*/target is base;
    `);
    strictEqual(doc, "Doc comment");
  });

  it("@param on child operation override parent @param", async () => {
    const doc = await getDocForParam(`
      /**
       * @param one Doc comment
       */
      op base(one: string): void;
      
      /**
       * @param one Override for child
       */
      op /*target*/target is base;
    `);
    strictEqual(doc, "Override for child");
  });

  it("augment @@doc wins over @param on child operation", async () => {
    const doc = await getDocForParam(`
      /**
       * @param one Doc comment
       */
      op base(one: string): void;
      
      /**
       * @param one Override for child
       */
      op /*target*/target is base;
      @@doc(target::parameters.one, "Override for child again");
    `);
    strictEqual(doc, "Override for child again");
  });

  it("spread model without @param keeps doc on property", async () => {
    const doc = await getDocForParam(`
      model A {
        @doc("Via model") one: string
      }
      op /*target*/target(...A): void;
    `);
    strictEqual(doc, "Via model");
  });

  it("@param override doc set from spread model", async () => {
    const doc = await getDocForParam(`
      model A {
        @doc("Via model") one: string
      }
      /**
       * @param one Doc comment
       */
      op /*target*/target(...A): void;
    `);
    strictEqual(doc, "Doc comment");
  });

  it("preserves @param docs through wrappers over templated operation instances", async () => {
    const { program, target } = await Tester.compile(t.code`
      /**
       * @param wrappedSelection Doc comment
       */
      op source<T>(wrappedSelection: T, other: string): void;
      model ParametersWrapper<O extends Reflection.Operation> {
        value: O::parameters;
      }
      alias WrappedParameters = ParametersWrapper<source<string>>;
      op ${t.op("target")}(...WrappedParameters.value::type): void;
    `);
    const parameter = target.parameters.properties.get("wrappedSelection")!;
    strictEqual(getDoc(program, parameter), "Doc comment");
    strictEqual(
      sourceText(getDocData(program, parameter)?.sourceTarget),
      "@param wrappedSelection Doc comment",
    );
  });

  it("preserves @param docs through nested wrappers over templated operation instances", async () => {
    const result = (await Tester.compile(t.code`
      /**
       * @param wrappedSelection Doc comment
       */
      op source<T>(wrappedSelection: T, other: string): void;
      model ParametersWrapper<O extends Reflection.Operation> {
        value: O::parameters;
      }
      model ModelWrapper<M extends Reflection.Model> {
        value: M;
      }
      alias WrappedParameters = ParametersWrapper<source<string>>;
      alias WrappedAgain = ModelWrapper<WrappedParameters.value::type>;
      op ${t.op("target")}(...WrappedAgain.value::type): void;
    `)) as any;
    const doc = getDoc(result.program, result.target.parameters.properties.get("wrappedSelection"));
    strictEqual(doc, "Doc comment");
  });

  it("preserves @param docs for named parameters through nested operation wrappers", async () => {
    const result = (await Tester.compile(t.code`
      /**
       * @param threadId Doc comment
       */
      op source<T>(threadId: T, other: string): void;
      model ParametersWrapper<O extends Reflection.Operation> {
        value: O::parameters;
      }
      model ModelWrapper<M extends Reflection.Model> {
        value: M;
      }
      alias WrappedParameters = ParametersWrapper<source<string>>;
      alias WrappedAgain = ModelWrapper<WrappedParameters.value::type>;
      op ${t.op("target")}(...WrappedAgain.value::type): void;
    `)) as any;
    const doc = getDoc(result.program, result.target.parameters.properties.get("threadId"));
    strictEqual(doc, "Doc comment");
  });

  it("preserves @param docs when augmenting a different operation parameter", async () => {
    const { program } = (await Tester.files({
      "source.tsp": `
        /**
         * @param threadId Doc comment
         */
        op createRun(threadId: string, body: string): void;
      `,
    }).compile(`
      import "./source.tsp";
      @@doc(createRun::parameters.body, "Renamed body");
    `)) as any;

    const createRun = program.getGlobalNamespaceType().operations.get("createRun");
    ok(createRun);
    strictEqual(getDoc(program, createRun.parameters.properties.get("threadId")!), "Doc comment");
    strictEqual(getDoc(program, createRun.parameters.properties.get("body")!), "Renamed body");
  });

  it("applies to distinct parameters", async () => {
    // One @param has a hyphen but the other does not (should handle both cases)
    const { addUser, program } = await Tester.compile(t.code`
    
    /**
     * This is the operation doc.
     * @param name This is the name param doc.
     * @param age - This is the age param doc.
     */
    op ${t.op("addUser")}(name: string, age: string): void;
    `);

    strictEqual(getDoc(program, addUser), "This is the operation doc.");
    strictEqual(
      getDoc(program, addUser.parameters.properties.get("name")!),
      "This is the name param doc.",
    );
    strictEqual(
      getDoc(program, addUser.parameters.properties.get("age")!),
      "This is the age param doc.",
    );
  });
});

describe("@prop", () => {
  async function getDocForProp(code: string): Promise<string | undefined> {
    const { target, program } = (await Tester.compile(code)) as any;
    ok(target, `Make sure to have /*target*/ marker in code.`);
    return getDoc(program, target.properties.get("one")!);
  }

  it("applies doc on param", async () => {
    const doc = await getDocForProp(`
      /**
       * @prop one Doc comment
       */
      model /*target*/target { one: string }
    `);
    strictEqual(doc, "Doc comment");
  });

  it("@doc on param wins", async () => {
    const doc = await getDocForProp(`
      /**
       * @prop one Doc comment
       */
      model /*target*/target { @doc("Explicit") one: string }
    `);
    strictEqual(doc, "Explicit");
  });

  it("augment @@doc on param wins", async () => {
    const doc = await getDocForProp(`
      /**
       * @prop one Doc comment
       */
      model /*target*/target { one: string }

      @@doc(target.one, "Override");
    `);
    strictEqual(doc, "Override");
  });

  it("carry over with model is", async () => {
    const doc = await getDocForProp(`
      /**
       * @prop one Doc comment
       */
      model Base { one: string }
      
      model /*target*/target is Base;
    `);
    strictEqual(doc, "Doc comment");
  });

  it("@prop on child operation override parent @prop", async () => {
    const doc = await getDocForProp(`
      /**
       * @prop one Doc comment
       */
      model Base { one: string }
      
      /**
       * @prop one Override for child
       */
      model /*target*/target is Base;
    `);
    strictEqual(doc, "Override for child");
  });

  it("augment @@doc wins over @prop on child operation", async () => {
    const doc = await getDocForProp(`
      /**
       * @prop one Doc comment
       */
      model Base { one: string }
      
      /**
       * @prop one Override for child
       */
      model /*target*/target is Base;
      @@doc(target.one, "Override for child again");
    `);
    strictEqual(doc, "Override for child again");
  });

  it("spread model without @prop keeps doc on property", async () => {
    const doc = await getDocForProp(`
      model Base {
        @doc("Via model") one: string
      }
      model /*target*/target { ...Base }
    `);
    strictEqual(doc, "Via model");
  });

  it("@prop override doc set from spread model", async () => {
    const doc = await getDocForProp(`
      model Base {
        @doc("Via model") one: string
      }
      /**
       * @prop one Doc comment
       */
      model /*target*/target { ...Base }
    `);
    strictEqual(doc, "Doc comment");
  });

  it("applies to distinct parameters", async () => {
    // One @prop has a hyphen but the other does not (should handle both cases)
    const { Base, program } = await Tester.compile(t.code`
    
    /**
     * This is the model doc.
     * @prop name This is the name prop doc.
     * @prop age - This is the age prop doc.
     */
    model ${t.model("Base")} { name: string, age: int32 }
    `);

    strictEqual(getDoc(program, Base), "This is the model doc.");
    strictEqual(getDoc(program, Base.properties.get("name")!), "This is the name prop doc.");
    strictEqual(getDoc(program, Base.properties.get("age")!), "This is the age prop doc.");
  });

  it("only the last of several doc comments applies", async () => {
    const { Base, program } = await Tester.compile(t.code`
    /**
     * @prop name First name
     * @prop age First age
     */
    /**
     * @prop name Second name
     */
    model ${t.model("Base")} { name: string, age: int32 }
    `);

    strictEqual(getDoc(program, Base.properties.get("name")!), "Second name");
    strictEqual(getDoc(program, Base.properties.get("age")!), undefined);
  });
});

describe("documentation source targets", () => {
  it("exposes the source of a property tag alongside its documentation text", async () => {
    const { Foo, program } = await Tester.compile(t.code`
      /** @prop name Documented */
      model ${t.model("Foo")} { name: string; }
    `);
    const docData = getDocData(program, Foo.properties.get("name")!);

    ok(docData);
    strictEqual(docData.value, "Documented");
    strictEqual(sourceText(docData.sourceTarget), "@prop name Documented");
  });

  it("finds effective comment and decorator sources, or undefined when absent", async () => {
    const { Foo, Decorated, program } = await Tester.compile(t.code`
      model ${t.model("Foo")} {
        /** Property documentation */
        name: string;
        other: string;
      }
      /** Original comment */
      @doc("Explicit documentation")
      model ${t.model("Decorated")} {}
    `);

    strictEqual(
      sourceText(getDocData(program, Foo.properties.get("name")!)?.sourceTarget),
      "/** Property documentation */",
    );
    strictEqual(getDocData(program, Foo.properties.get("other")!), undefined);
    strictEqual(getDoc(program, Decorated), "Explicit documentation");
    strictEqual(
      sourceText(getDocData(program, Decorated)?.sourceTarget),
      '@doc("Explicit documentation")',
    );
  });

  it("returns undefined for documentation on a programmatically created type", async () => {
    const { program } = await Tester.compile("");
    const model = $(program).model.create({
      name: "Programmatic",
      properties: {},
      decorators: [[$doc, "Programmatic documentation"]],
    });

    const docData = getDocData(program, model);
    ok(docData);
    strictEqual(docData.value, "Programmatic documentation");
    strictEqual(docData.sourceTarget, undefined);
  });

  it("uses the declaration when multiple comments contribute to the main documentation", async () => {
    const { Foo, program } = await Tester.compile(t.code`
      /** First */
      /** Second */
      model ${t.model("Foo")} {}
    `);

    strictEqual(getDoc(program, Foo), "FirstSecond");
    strictEqual(getDocData(program, Foo)?.sourceTarget, Foo.node);
  });

  it("preserves an augmented decorator as the source through property spreads", async () => {
    const { Source, Copy, program } = await Tester.compile(t.code`
      model ${t.model("Source")} { name: string; }
      @@doc(Source.name, "Augmented documentation");
      model ${t.model("Copy")} { ...Source; }
    `);
    const source = getDocData(program, Source.properties.get("name")!)?.sourceTarget;
    const copy = getDocData(program, Copy.properties.get("name")!)?.sourceTarget;

    strictEqual(sourceText(source), '@@doc(Source.name, "Augmented documentation");');
    strictEqual(copy, source);
  });

  it("tracks property tag overrides, including unchanged and empty text", async () => {
    const { Source, Middle, Copy, Empty, program } = await Tester.compile(t.code`
      model ${t.model("Source")} {
        /** Shared text */
        name: string;
      }
      /** @prop name Shared text */
      model ${t.model("Middle")} { ...Source; }
      model ${t.model("Copy")} { ...Middle; }
      /** @prop name */
      model ${t.model("Empty")} { ...Source; }
    `);
    const source = getDocData(program, Source.properties.get("name")!)?.sourceTarget;
    const middle = getDocData(program, Middle.properties.get("name")!)?.sourceTarget;
    const copy = getDocData(program, Copy.properties.get("name")!)?.sourceTarget;

    strictEqual(sourceText(source), "/** Shared text */");
    strictEqual(sourceText(middle), "@prop name Shared text");
    strictEqual(copy, middle);
    strictEqual(getDocData(program, Empty.properties.get("name")!)?.sourceTarget, source);
    strictEqual(getDoc(program, Empty.properties.get("name")!), "Shared text");
  });

  it("preserves parameter comment overrides across copied operations", async () => {
    const { source, middle, copy, program } = await Tester.compile(t.code`
      /** @param name Original */
      op ${t.op("source")}(name: string): void;
      /** @param name Override */
      op ${t.op("middle")} is source;
      op ${t.op("copy")} is middle;
    `);
    const original = getDocData(program, source.parameters.properties.get("name")!)?.sourceTarget;
    const override = getDocData(program, middle.parameters.properties.get("name")!)?.sourceTarget;
    const copied = getDocData(program, copy.parameters.properties.get("name")!)?.sourceTarget;

    strictEqual(sourceText(original), "@param name Original");
    strictEqual(sourceText(override), "@param name Override");
    strictEqual(copied, override);
  });

  it("locates operation return and error documentation independently", async () => {
    const { source, copy, program } = await Tester.compile(t.code`
      /**
       * @returns Result documentation
       * @errors Error documentation
       */
      op ${t.op("source")}(): string;
      @returnsDoc("Explicit result")
      op ${t.op("copy")} is source;
    `);

    ok(
      sourceText(getReturnsDocData(program, source)?.sourceTarget).startsWith(
        "@returns Result documentation",
      ),
    );
    strictEqual(
      sourceText(getReturnsDocData(program, copy)?.sourceTarget),
      '@returnsDoc("Explicit result")',
    );
    const errorSource = getErrorsDocData(program, source)?.sourceTarget;
    ok(sourceText(errorSource).startsWith("@errors Error documentation"));
    strictEqual(getErrorsDocData(program, copy)?.sourceTarget, errorSource);
  });

  it("honors suppression at the source of copied documentation", async () => {
    const { Middle, Copy, Other, program } = await Tester.compile(t.code`
      model Source { name: string; }
      #suppress "deprecated" "Intentional"
      /** @prop name Suppressed documentation */
      model ${t.model("Middle")} { ...Source; }
      model ${t.model("Copy")} { ...Middle; }
      /** @prop name Other documentation */
      model ${t.model("Other")} { ...Source; }
    `);
    const target = getDocData(program, Copy.properties.get("name")!)?.sourceTarget;
    strictEqual(target, getDocData(program, Middle.properties.get("name")!)?.sourceTarget);
    ok(target);
    const otherTarget = getDocData(program, Other.properties.get("name")!)?.sourceTarget;
    ok(otherTarget);

    program.reportDiagnostic({ code: "deprecated", severity: "warning", message: "test", target });
    program.reportDiagnostic({
      code: "deprecated",
      severity: "warning",
      message: "test",
      target: otherTarget,
    });
    expectDiagnostics(program.diagnostics, [{ code: "deprecated" }]);
    strictEqual(program.diagnostics[0].target, otherTarget);
    strictEqual(sourceText(otherTarget), "@prop name Other documentation");
  });
});
