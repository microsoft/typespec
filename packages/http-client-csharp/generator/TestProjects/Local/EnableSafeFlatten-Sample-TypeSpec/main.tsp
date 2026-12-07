// Use the shared flatten fixture with a different SDK namespace.
import "../Sample-TypeSpec/flatten.tsp";

@@service(SampleTypeSpec, #{ title: "Safe flatten test service" });
@@TypeSpec.Http.server(
  SampleTypeSpec,
  "{sampleTypeSpecUrl}",
  "Endpoint Service",
  {
    sampleTypeSpecUrl: url,
  }
);
@@Azure.ClientGenerator.Core.clientNamespace(SampleTypeSpec, "SafeFlattenSample");
