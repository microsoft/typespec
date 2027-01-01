import { expectDiagnosticEmpty, expectDiagnostics } from "@typespec/compiler/testing";
import { deepStrictEqual, ok, strictEqual } from "assert";
import { it } from "vitest";
import { compileOperations, getOperationsWithServiceNamespace, Tester } from "./test-host.js";

it.each(["MergePatchCreateOrUpdate", "MergePatchUpdate"])(
  "Http.%s resources keep read-only keys out of the request body",
  async (transform) => {
    const [ops, diagnostics] = await getOperationsWithServiceNamespace(
      `
        @resource("/foos")
        model Foo {
          @key
          @visibility(Lifecycle.Read)
          id: string;
          one: "two";
        }
        op doStuff(@body foo: Http.TRANSFORM<Foo>): void;
      `.replace("TRANSFORM", transform),
    );
    expectDiagnosticEmpty(diagnostics);
    const type = ops[0].parameters.body?.type;
    ok(type?.kind === "Model");
    deepStrictEqual([...type.properties.keys()], ["one"]);
  },
);

it("merge patch resources use a read-only key for routing", async () => {
  const [ops, diagnostics] = await compileOperations(`
    using Rest.Resource;

    @resource("foos")
    model Foo {
      @key
      @visibility(Lifecycle.Read)
      id: string;

      name?: string;
    }

    @autoRoute
    @patch
    op doStuff(
      ...KeysOf<Http.MergePatchUpdate<Foo>>,
      @body foo: Http.MergePatchUpdate<Foo>
    ): void;
  `);
  expectDiagnosticEmpty(diagnostics);
  strictEqual(ops[0].path, "/foos/{id}");
  strictEqual(ops[0].params.body, "foo");
});

it("merge patch of a resource without a key still reports an error", async () => {
  const diagnostics = await Tester.diagnose(`
    @resource("foos")
    model Foo {
      name: string;
    }

    op doStuff(@body foo: Http.MergePatchUpdate<Foo>): void;
  `);
  expectDiagnostics(diagnostics, [
    {
      code: "@typespec/rest/resource-missing-key",
      message:
        "Type 'Foo' is used as a resource and therefore must have a key. Use @key to designate a property as the key.",
    },
    {
      code: "@typespec/rest/resource-missing-key",
      message:
        "Type 'FooMergePatchUpdate' is used as a resource and therefore must have a key. Use @key to designate a property as the key.",
    },
  ]);
});
