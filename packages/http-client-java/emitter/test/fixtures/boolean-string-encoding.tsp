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

@route("/boolean")
@post
op roundTrip(@header contentType: "application/json", @body @encode(string) body: boolean): {
  @header contentType: "application/json";
  @body @encode(string) body: boolean;
};

@route("/boolean/optional")
@post
op optionalBody(
  @header contentType: "application/json",
  @body @encode(string) body?: boolean,
): void;

@encode(string)
scalar EncodedBoolean extends boolean;

@route("/encoded-boolean")
@post
op scalarRoundTrip(@body body: EncodedBoolean): EncodedBoolean;
