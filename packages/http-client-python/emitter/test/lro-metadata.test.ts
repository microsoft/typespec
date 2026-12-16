import { expectDiagnostics } from "@typespec/compiler/testing";
import { expect, it } from "vitest";
import { emitCodeModel } from "./test-host.js";

it.each([true, false])(
  "emits selected LRO paths without changing unannotated operations (%s)",
  async (annotated) => {
    const { codeModel, diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Usage { tokens: int32; }
    model BaseStatus {
      ${annotated ? "@lroStatusMetadata" : ""}
      @clientName("progress")
      @encodedName("application/json", "wire.progress")
      usage?: Usage;
    }
    model Monitor extends BaseStatus {
      ${annotated ? "@lroOperationId" : ""}
      @encodedName("application/json", "server-id")
      id: string;
      status: Foundations.OperationState;
      result?: string;
    }
    @get @route("/operations/{id}/status")
    op poll(${annotated ? "@lroOperationId" : ""} @path id: string): Monitor;
    @post @route("/jobs")
    @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> &
      Foundations.LongRunningStatusLocation<Monitor>;
  `);
    expectDiagnostics(diagnostics, []);
    const client = codeModel.clients[0] as {
      operationGroups: {
        operations: { name: string; lroMetadata?: { operationIdProperty?: string } }[];
      }[];
    };
    const start = client.operationGroups
      .flatMap((group) => group.operations)
      .find((op) => op.name === "start");
    expect(start).toBeDefined();
    if (!annotated) {
      expect(start).not.toHaveProperty("lroMetadata");
      return;
    }
    expect(start?.lroMetadata).not.toHaveProperty("operationIdProperty");
    expect(start).toEqual(
      expect.objectContaining({
        name: "start",
        discriminator: "lro",
        lroMetadata: expect.objectContaining({
          responseModel: expect.objectContaining({ name: "Monitor" }),
          statusMetadata: [{ propertySegments: ["wire.progress"] }],
          operationIdPath: ["server-id"],
          operationIdUri: {
            location: "ResponseHeader",
            property: "Operation-Location",
            pattern: "/operations/(?P<operation_id>[^/]+)/status/?$",
          },
          initialResponseIsMonitor: true,
        }),
      }),
    );
  },
);

it("emits an operation ID property name only when configured", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Monitor {
      @lroOperationId
      id: string;
      status: Foundations.OperationState;
    }
    @get @route("/operations/{id}")
    op poll(@path id: string): Monitor;
    #suppress "@azure-tools/typespec-client-generator-core/client-option" "configure the Python poller operation ID property"
    @clientOption("lroOperationIdProperty", "id", "python")
    @post @route("/jobs")
    @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> &
      Foundations.LongRunningStatusLocation<Monitor>;
  `);
  expectDiagnostics(diagnostics, []);
  const client = codeModel.clients[0] as {
    operationGroups: {
      operations: { name: string; lroMetadata?: { operationIdProperty?: string } }[];
    }[];
  };
  const start = client.operationGroups
    .flatMap((group) => group.operations)
    .find((op) => op.name === "start");
  expect(start?.lroMetadata?.operationIdProperty).toBe("id");
});

it.each(["namespace", "client"])("inherits both poller options from the %s", async (scope) => {
  const options = `
    #suppress "@azure-tools/typespec-client-generator-core/client-option" "configure the Python poller"
    @clientOption("lroPollerName", "SharedPoller", "python")
    @clientOption("lroOperationIdProperty", "id", "python")
  `;
  const operationsSpec = `
    @post @route("/jobs") @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> & Foundations.LongRunningStatusLocation<Monitor>;
    #suppress "@azure-tools/typespec-client-generator-core/client-option" "override the Python poller"
    @clientOption("lroPollerName", "OtherPoller", "python")
    @post @route("/other-jobs") @pollingOperation(poll)
    op other(): Foundations.AcceptedResponse<Monitor> & Foundations.LongRunningStatusLocation<Monitor>;
  `;
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    ${scope === "namespace" ? options : ""}
    @service namespace Test {
      model Monitor { @lroOperationId id: string; status: Foundations.OperationState; }
      @get @route("/operations/{id}") op poll(@path id: string): Monitor;
      ${
        scope === "client"
          ? `${options} @client({service: Test}) interface Jobs { ${operationsSpec} }`
          : operationsSpec
      }
    }
  `);
  expectDiagnostics(diagnostics, []);
  const [client] = codeModel.clients as {
    operationGroups: { operations: { name: string; lroMetadata?: unknown }[] }[];
  }[];
  const operations = client.operationGroups.flatMap((group) => group.operations);
  for (const [name, pollerName] of [
    ["start", "SharedPoller"],
    ["other", "OtherPoller"],
  ]) {
    expect(operations.find((op) => op.name === name)?.lroMetadata).toMatchObject({
      pollerName,
      operationIdProperty: "id",
    });
  }
});

it.each([
  ["AnalyzeLROPoller", "AnalyzeLROPoller", []],
  ["MetadataLROPoller", "MetadataLROPoller", []],
  ["AsyncMetadataLROPoller", undefined, ["@typespec/http-client-python/invalid-lro-poller-name"]],
  ["LROPoller", undefined, ["@typespec/http-client-python/invalid-lro-poller-name"]],
  ["T", undefined, ["@typespec/http-client-python/invalid-lro-poller-name"]],
  ["Mapping", undefined, ["@typespec/http-client-python/invalid-lro-poller-name"]],
  ["LROBasePolling", undefined, ["@typespec/http-client-python/invalid-lro-poller-name"]],
  ["class", undefined, ["@typespec/http-client-python/invalid-lro-poller-name"]],
  ["Invalid-Name", undefined, ["@typespec/http-client-python/invalid-lro-poller-name"]],
])("emits the configured LRO poller name (%s)", async (name, expected, codes) => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Monitor { @lroOperationId id: string; status: Foundations.OperationState; }
    @get @route("/operations/{id}") op poll(@path id: string): Monitor;
    #suppress "@azure-tools/typespec-client-generator-core/client-option" "rename the Python poller"
    @clientOption("lroPollerName", "${name}", "python")
    @post @route("/jobs") @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> & Foundations.LongRunningStatusLocation<Monitor>;
  `);
  expectDiagnostics(
    diagnostics,
    codes.map((code) => ({ code, severity: "warning" })),
  );
  const client = codeModel.clients[0] as {
    operationGroups: {
      operations: { name: string; lroMetadata?: { pollerName?: string } }[];
    }[];
  };
  const start = client.operationGroups
    .flatMap((group) => group.operations)
    .find((op) => op.name === "start");
  expect(start?.lroMetadata?.pollerName).toBe(expected);
});

it.each([
  "class",
  "invalid-name",
  "details",
  "_lro_metadata",
  "__init__",
  "from_continuation_token",
  "add_done_callback",
  "remove_done_callback",
])("warns for invalid LRO operation ID properties (%s)", async (name) => {
  const { diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Monitor { @lroOperationId id: string; status: Foundations.OperationState; }
    @get @route("/operations/{id}") op poll(@path id: string): Monitor;
    #suppress "@azure-tools/typespec-client-generator-core/client-option" "configure the Python poller operation ID property"
    @clientOption("lroOperationIdProperty", "${name}", "python")
    @post @route("/jobs") @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> & Foundations.LongRunningStatusLocation<Monitor>;
  `);
  expectDiagnostics(diagnostics, {
    code: "@typespec/http-client-python/invalid-lro-operation-id-property",
    severity: "warning",
  });
});

it.each(["{+id}", "{id*}", "{id}-{version}", "{version}.{id}"])(
  "diagnoses unsupported operation-ID URI templates (%s)",
  async (segment) => {
    const { diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Monitor { status: Foundations.OperationState; result?: string; }
    @get @route("/operations/${segment}/status")
    op poll(@lroOperationId @path id: string, @path version?: string): Monitor;
    @post @route("/jobs")
    @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> &
      Foundations.LongRunningStatusLocation<Monitor>;
  `);
    expectDiagnostics(diagnostics, {
      code: "@typespec/http-client-python/unsupported-lro-operation-id-template",
      severity: "warning",
    });
  },
);

it("emits a path pattern for URI templates with other parameters and query expansions", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Monitor { status: Foundations.OperationState; result?: string; }
    @get @route("/v1.0/{account}/operations/{id}/status")
    op poll(@path account: string, @lroOperationId @path id: string, @query apiVersion?: string): Monitor;
    @post @route("/v1.0/{account}/jobs")
    @pollingOperation(poll)
    op start(@path account: string): Foundations.AcceptedResponse<Monitor> &
      Foundations.LongRunningStatusLocation<Monitor>;
  `);
  expectDiagnostics(diagnostics, []);
  const client = codeModel.clients[0] as {
    operationGroups: {
      operations: { name: string; lroMetadata?: { operationIdUri?: unknown } }[];
    }[];
  };
  const start = client.operationGroups
    .flatMap((group) => group.operations)
    .find((op) => op.name === "start");
  expect(start?.lroMetadata?.operationIdUri).toEqual({
    location: "ResponseHeader",
    property: "Operation-Location",
    pattern: "/v1\\.0/[^/]+/operations/(?P<operation_id>[^/]+)/status/?$",
  });
  expect(start?.lroMetadata).not.toHaveProperty("responseModel");
});

it("allows suppressing the unsupported operation-ID URI template warning", async () => {
  const { diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Monitor { status: Foundations.OperationState; result?: string; }
    @get @route("/operations/{id}-{version}/status")
    op poll(
      #suppress "@typespec/http-client-python/unsupported-lro-operation-id-template" "ID is read from the body"
      @lroOperationId @path id: string,
      @path version: string,
    ): Monitor;
    @post @route("/jobs")
    @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> &
      Foundations.LongRunningStatusLocation<Monitor>;
  `);
  expectDiagnostics(diagnostics, []);
});

it("keeps an ID with literal text around it in its own path segment", async () => {
  const { codeModel, diagnostics } = await emitCodeModel(`
    import "@azure-tools/typespec-azure-core";
    import "@azure-tools/typespec-client-generator-core";
    using TypeSpec.Http;
    using Azure.Core;
    using Azure.ClientGenerator.Core;

    @service namespace Test;
    model Monitor { status: Foundations.OperationState; result?: string; }
    @get @route("/operations/job-{id}/status")
    op poll(@lroOperationId @path id: string): Monitor;
    @post @route("/jobs")
    @pollingOperation(poll)
    op start(): Foundations.AcceptedResponse<Monitor> &
      Foundations.LongRunningStatusLocation<Monitor>;
  `);
  expectDiagnostics(diagnostics, []);
  const start = (
    codeModel.clients[0] as {
      operationGroups: {
        operations: { name: string; lroMetadata?: { operationIdUri?: { pattern: string } } }[];
      }[];
    }
  ).operationGroups
    .flatMap((group) => group.operations)
    .find((op) => op.name === "start");
  expect(start?.lroMetadata?.operationIdUri?.pattern).toBe(
    "/operations/job-(?P<operation_id>[^/]+)/status/?$",
  );
});
