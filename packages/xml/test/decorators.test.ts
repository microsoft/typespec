import { resolveEncodedName, type Model } from "@typespec/compiler";
import { expectDiagnostics, t, type TesterInstance } from "@typespec/compiler/testing";
import { beforeEach, describe, expect, it } from "vitest";
import { getNs, isAttribute, isUnwrapped } from "../src/decorators.js";
import { Tester } from "./test-host.js";

let runner: TesterInstance;

beforeEach(async () => {
  runner = await Tester.createInstance();
});

describe("@name", () => {
  it.each([
    ["model", `@test @Xml.name("XmlName") model Blob {}`],
    ["model prop", `model Blob {@Xml.name("XmlName") @test title:string}`],
    ["scalar", `@Xml.name("XmlName") @test scalar Blob extends string;`],
  ])("%s", async (_, code) => {
    const result = await runner.compile(t.code`${code}`);
    const curr = (result.Blob || result.title) as Model;
    expect(resolveEncodedName(runner.program, curr, "application/xml")).toEqual("XmlName");
  });
});

describe("@attribute", () => {
  it("mark property as being an attribute", async () => {
    const { id } = await runner.compile(t.code`model Blob {
      @Xml.attribute ${t.modelProperty("id")} : string
    }`);

    expect(isAttribute(runner.program, id)).toBe(true);
  });

  it("returns false if property is not decorated", async () => {
    const { id } = await runner.compile(t.code`model Blob {
      ${t.modelProperty("id")} : string
    }`);

    expect(isAttribute(runner.program, id)).toBe(false);
  });
});

describe("@unwrapped", () => {
  it("mark property as to not be wrapped", async () => {
    const { id } = await runner.compile(t.code`model Blob {
      @Xml.unwrapped ${t.modelProperty("id")} : string
    }`);

    expect(isUnwrapped(runner.program, id)).toBe(true);
  });

  it("returns false if property is not decorated", async () => {
    const { id } = await runner.compile(t.code`model Blob {
      ${t.modelProperty("id")} : string
    }`);

    expect(isUnwrapped(runner.program, id)).toBe(false);
  });
});

describe("@ns", () => {
  it("provide the namespace and prefix using string", async () => {
    const { id } = await runner.compile(t.code`
      model Blob {
        @Xml.ns("https://example.com/ns1", "ns1") ${t.modelProperty("id")} : string;
      }
    `);

    expect(getNs(runner.program, id)).toEqual({
      namespace: "https://example.com/ns1",
      prefix: "ns1",
    });
  });

  it("doesn't carry over to children", async () => {
    const { id } = await runner.compile(t.code`
      @Xml.ns("https://example.com/ns1", "ns1") 
        model Blob {
        ${t.modelProperty("id")} : string;
      }
    `);

    expect(getNs(runner.program, id)).toBeUndefined();
  });

  it("provide the namespace using enum declaration", async () => {
    const { id } = await runner.compile(t.code`
      @Xml.nsDeclarations
      enum Namespaces {
        ns1: "https://example.com/ns1",
        ns2: "https://example.com/ns2"
      }
      
      model Blob {
         @Xml.ns(Namespaces.ns2) ${t.modelProperty("id")} : string;
      }
    `);

    expect(getNs(runner.program, id)).toEqual({
      namespace: "https://example.com/ns2",
      prefix: "ns2",
    });
  });

  it("emit warning if target enum is missing @nsDeclarations decorator", async () => {
    const diagnostics = await runner.diagnose(`
      enum Namespaces {
        ns1: "https://example.com/ns1",
      }
      
      model Blob {
        @Xml.ns(Namespaces.ns1) id : string;
      }
    `);

    expectDiagnostics(diagnostics, {
      code: "@typespec/xml/ns-enum-not-declaration",
      message: "Enum member used as namespace must be part of an enum marked with @nsDeclaration.",
    });
  });

  it("emit warning if target enum member is missing a value", async () => {
    const diagnostics = await runner.diagnose(`
      @Xml.nsDeclarations
      enum Namespaces {
        ns1
      }
      
      model Blob {
        @Xml.ns(Namespaces.ns1) id : string;
      }
    `);

    expectDiagnostics(diagnostics, {
      code: "@typespec/xml/invalid-ns-declaration-member",
      message: "Enum member ns1 must have a value that is the XML namespace url.",
    });
  });

  it("emit warning if target enum member value is a number", async () => {
    const diagnostics = await runner.diagnose(`
      @Xml.nsDeclarations
      enum Namespaces {
        ns1: 1
      }
      
      model Blob {
        @Xml.ns(Namespaces.ns1) id : string;
      }
    `);

    expectDiagnostics(diagnostics, {
      code: "@typespec/xml/invalid-ns-declaration-member",
      message: "Enum member ns1 must have a value that is the XML namespace url.",
    });
  });

  it("emit error if missing the 2nd argument", async () => {
    const diagnostics = await runner.diagnose(`
      model Blob {
        @Xml.ns("https://example.com/ns1") id : string;
      }
    `);

    expectDiagnostics(diagnostics, {
      code: "@typespec/xml/ns-missing-prefix",
      message: "When using a string namespace you must provide a prefix as the 2nd argument.",
    });
  });

  it("emit error if providing prefix param with enum member namespace", async () => {
    const diagnostics = await runner.diagnose(`
      @Xml.nsDeclarations
      enum Namespaces {
        ns1: "https://example.com/ns1"
      }
      
      model Blob {
        @Xml.ns(Namespaces.ns1, "ns2") id : string;
      }
    `);

    expectDiagnostics(diagnostics, {
      code: "@typespec/xml/prefix-not-allowed",
      message: "@ns decorator cannot have the prefix parameter set when using an enum member.",
    });
  });

  it("emit error if namespace is not a valid url", async () => {
    const diagnostics = await runner.diagnose(`
      model Blob {
        @Xml.ns("notvalidurl", "ns2") id : string;
      }
    `);

    expectDiagnostics(diagnostics, {
      code: "@typespec/xml/ns-not-uri",
      message: "Namespace namespace is not a valid URI.",
    });
  });
});

describe("xml name validation", () => {
  it.each(["Blob", "_a", "a-b.c", "ns:Blob", "é", "名前", "a1"])(
    "accepts %j in @name",
    async (name) => {
      const diagnostics = await runner.diagnose(`@Xml.name(${JSON.stringify(name)}) model Blob {}`);
      expectDiagnostics(diagnostics, []);
    },
  );

  it.each(["", "1abc", "-a", "a b", "a<b", "a&b", "a/b", "a\u2000b"])(
    "rejects %j in @name",
    async (name) => {
      const diagnostics = await runner.diagnose(
        `model Blob { @Xml.name(${JSON.stringify(name)}) prop: string }`,
      );
      expectDiagnostics(diagnostics, { code: "@typespec/xml/invalid-xml-name" });
    },
  );

  it("does not set the encoded name when invalid", async () => {
    const [{ Blob }] = await runner.compileAndDiagnose(
      t.code`@Xml.name("1abc") model ${t.model("Blob")} {}`,
    );
    expect(resolveEncodedName(runner.program, Blob, "application/xml")).toEqual("Blob");
  });

  it("rejects an invalid prefix in @ns", async () => {
    const diagnostics = await runner.diagnose(
      `@Xml.ns("http://example.com/ns", "1bad") model Blob {}`,
    );
    expectDiagnostics(diagnostics, { code: "@typespec/xml/invalid-xml-prefix" });
  });

  it("rejects a prefix containing a colon in @ns", async () => {
    const diagnostics = await runner.diagnose(
      `@Xml.ns("http://example.com/ns", "a:b") model Blob {}`,
    );
    expectDiagnostics(diagnostics, { code: "@typespec/xml/invalid-xml-prefix" });
  });

  it("accepts a valid prefix in @ns", async () => {
    const diagnostics = await runner.diagnose(
      `@Xml.ns("http://example.com/ns", "ns1") model Blob {}`,
    );
    expectDiagnostics(diagnostics, []);
  });

  it("rejects an enum member whose name is not a valid prefix", async () => {
    const [{ id }, diagnostics] = await runner.compileAndDiagnose(t.code`
      @Xml.nsDeclarations
      enum Namespaces {
        \`1bad\`: "https://example.com/ns1",
      }

      model Blob {
        @Xml.ns(Namespaces.\`1bad\`) ${t.modelProperty("id")}: string;
      }
    `);
    expectDiagnostics(diagnostics, { code: "@typespec/xml/invalid-xml-prefix" });
    expect(getNs(runner.program, id)).toBeUndefined();
  });
});
