import "@typespec/http";

using Http;

@service
namespace BooleanStringEncoding;

model BooleanValues {
  @encode(string)
  encoded: boolean;

  ordinary: boolean;
}

@route("/boolean-values")
@post
op send(@body body: BooleanValues): BooleanValues;
