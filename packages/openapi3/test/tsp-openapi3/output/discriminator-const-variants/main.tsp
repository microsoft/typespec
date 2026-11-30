import "@typespec/http";
import "@typespec/openapi";
import "@typespec/openapi3";

using Http;
using OpenAPI;

@service(#{ title: "(title)" })
@info(#{ version: "0.0.0" })
namespace title;

@discriminated(#{ envelope: "none", discriminatorPropertyName: "kind" })
@oneOf
union Pet {
  cat: Cat,
  dog: Dog,
}

model Cat {
  kind: "cat";
}

model Dog {
  kind: "dog";
}
