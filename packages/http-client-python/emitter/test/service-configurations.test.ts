import { expectDiagnostics } from "@typespec/compiler/testing";
import { expect, it } from "vitest";
import { AzureServiceConfigurationsTester, emitCodeModel } from "./test-host.js";

it.each([false, true])(
  "merges template parameters or keeps a caller-supplied endpoint (%s)",
  async (callerSupplied) => {
    const { codeModel, diagnostics } = await emitCodeModel(
      `
      import "@typespec/http";
      import "@azure-tools/typespec-azure-core";
      import "@azure-tools/typespec-client-generator-core";
      using TypeSpec.Http;
      using Azure.Core;
      using Azure.ClientGenerator.Core;

      model Auth is OAuth2Auth<[{type: OAuth2FlowType.clientCredentials,
        tokenUrl: "https://example.com/token", scopes: ["https://example.com/.default"]}]>;
      model PublicParameters {
        @clientName("account", "python") publicName: string;
      }
      model GovernmentParameters {
        @clientName("account", "python") governmentName: int32;
        regionName: string = "west";
      }
      model EndpointParameters { endpoint: url; }

      const Configurations: Record<AzureServiceConfiguration> = #{
        public: #{
          endpoint: "${callerSupplied ? "{endpoint}" : "https://{publicName}.example"}",
          parameters: typeref(${callerSupplied ? "EndpointParameters" : "PublicParameters"}),
          authentication: typeref(Auth),
        },
        government: #{
          endpoint: "${callerSupplied ? "{endpoint}" : "https://{governmentName}.{regionName}.example"}",
          parameters: typeref(${callerSupplied ? "EndpointParameters" : "GovernmentParameters"}),
          authentication: typeref(Auth),
        },
      };
      @service @azureServiceConfigurations(Configurations) namespace Test {
        @get op ping(): void;
      }
    `,
      { flavor: "azure" },
      AzureServiceConfigurationsTester,
    );
    expectDiagnostics(diagnostics, []);
    if (callerSupplied) {
      expect(codeModel.clients[0]).toHaveProperty(
        "serviceConfigurations.callerSuppliedEndpoint",
        true,
      );
      expect(codeModel.clients[0]).toHaveProperty(
        "parameters",
        expect.arrayContaining([
          expect.objectContaining({ clientName: "endpoint", location: "other", optional: false }),
        ]),
      );
      return;
    }
    const account = expect.objectContaining({
      clientName: "account",
      location: "other",
      optional: false,
      type: expect.objectContaining({
        type: "combined",
        types: [
          expect.objectContaining({ type: "string" }),
          expect.objectContaining({ type: "integer" }),
        ],
      }),
    });
    expect(codeModel.clients[0]).toHaveProperty("serviceConfigurations.configurations", [
      expect.objectContaining({
        name: "public",
        parameters: [expect.objectContaining({ wireName: "publicName", parameter: account })],
      }),
      expect.objectContaining({
        name: "government",
        parameters: [
          expect.objectContaining({ wireName: "governmentName", parameter: account }),
          expect.objectContaining({ wireName: "regionName", defaultValue: "west" }),
        ],
      }),
    ]);
  },
);

it.each([false, true])(
  "emits paired configurations only with multiple entries (%s)",
  async (multiple) => {
    const { codeModel, diagnostics } = await emitCodeModel(
      `
    import "@typespec/http";
    import "@azure-tools/typespec-azure-core";
    using TypeSpec.Http;
    using Azure.Core;
    model PublicAuth is OAuth2Auth<[{type: OAuth2FlowType.clientCredentials,
      tokenUrl: "https://example.com/public", scopes: ["https://public.example/.default"]}]>;
    model GovAuth is OAuth2Auth<[{type: OAuth2FlowType.clientCredentials,
      tokenUrl: "https://example.com/gov", scopes: ["https://gov.example/.default"]}]>;
    const Configurations: Record<AzureServiceConfiguration> = #{
      ${multiple ? 'government: #{endpoint: "https://gov.example", authentication: typeref(GovAuth)},' : ""}
      public: #{endpoint: "https://public.example", authentication: typeref(PublicAuth)},
    };
    @service @azureServiceConfigurations(Configurations) namespace Test {
      @get op ping(): void;
    }
  `,
      { flavor: "azure" },
      AzureServiceConfigurationsTester,
    );
    expectDiagnostics(diagnostics, []);
    if (!multiple) {
      expect(codeModel.clients[0]).not.toHaveProperty("serviceConfigurations");
      return;
    }
    expect(codeModel.clients[0]).toHaveProperty("serviceConfigurations", {
      defaultConfiguration: "public",
      configurations: [
        {
          name: "public",
          endpoint: "https://public.example",
          parameters: [],
          scopes: ["https://public.example/.default"],
        },
        {
          name: "government",
          endpoint: "https://gov.example",
          parameters: [],
          scopes: ["https://gov.example/.default"],
        },
      ],
    });
  },
);
