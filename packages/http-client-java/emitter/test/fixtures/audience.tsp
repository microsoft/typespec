import "@typespec/http";
import "@azure-tools/typespec-azure-core";
import "@azure-tools/typespec-client-generator-core";

using TypeSpec.Http;
using Azure.Core;
using Azure.ClientGenerator.Core;

@service
@azureServiceConfigurations(Configurations)
namespace AudienceTest;

model PublicAuth
  is OAuth2Auth<[
    {
      type: OAuth2FlowType.clientCredentials;
      tokenUrl: "https://login.example.com/token";
      scopes: ["https://public.example.com/.default"];
    }
  ]>;

model GovernmentAuth
  is OAuth2Auth<[
    {
      type: OAuth2FlowType.clientCredentials;
      tokenUrl: "https://login.example.com/token";
      scopes: ["https://government.example.com//.default"];
    }
  ]>;

model ChinaAuth
  is OAuth2Auth<[
    {
      type: OAuth2FlowType.clientCredentials;
      tokenUrl: "https://login.example.com/token";
      scopes: ["https://china.example.com/.default"];
    }
  ]>;

const Configurations: Record<AzureServiceConfiguration> = #{
  government: #{
    endpoint: "https://government.example.com",
    authentication: typeref(GovernmentAuth),
  },
  public: #{ endpoint: "https://public.example.com", authentication: typeref(PublicAuth) },
  china: #{ endpoint: "https://china.example.com", authentication: typeref(ChinaAuth) },
};

@client({
  service: AudienceTest,
  name: "AlphaClient",
})
interface AlphaClient {
  @get @route("/alpha") get(): string;
}

@client({
  service: AudienceTest,
  name: "BetaClient",
})
interface BetaClient {
  @get @route("/beta") get(): string;
}

@@clientServiceAudience(
  AudienceTest,
  #{ name: "CustomAudience", members: #{ government: "CustomGovernment" } },
  "java"
);
