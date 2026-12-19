# Should not encode a bytes data when the body is bytes

## TypeSpec

```tsp
@service
namespace Test;

model BytesBody {
  value: bytes;
}

@route("/default")
op foo(...BytesBody): BytesBody;
```

## Operation

```ts src/api/testClientOperations.ts function foo
export async function foo(
  client: TestClientContext,
  value: Uint8Array<ArrayBuffer>,
  options?: FooOptions,
): Promise<BytesBody> {
  const path = parse("/default").expand({});
  const httpRequestOptions = {
    headers: {},
    body: {
      value: encodeUint8Array(value, "base64")!,
    },
  };
  const response = await client.pathUnchecked(path).post(httpRequestOptions);

  if (typeof options?.operationOptions?.onResponse === "function") {
    options?.operationOptions?.onResponse(response);
  }
  if (
    +response.status === 200 &&
    response.headers["content-type"]?.split(";")[0].trim().toLowerCase() === "application/json"
  ) {
    return jsonBytesBodyToApplicationTransform(response.body)!;
  }
  throw createRestError(response);
}
```

## Deserializer

```ts src/models/internal/serializers.ts function jsonBytesBodyToApplicationTransform
export function jsonBytesBodyToApplicationTransform(input_?: any): BytesBody {
  if (!input_) {
    return input_ as any;
  }
  return {
    value: decodeBase64(input_.value)!,
  }!;
}
```

# Should decode a bytes body when the declared JSON content type has parameters and mixed case

## TypeSpec

```tsp
@service
namespace Test;

@route("/default")
op foo(): {
  @header("Content-Type") contentType: "Application/JSON; charset=utf-8";
  @body body: bytes;
};
```

## Operation

```ts src/api/testClientOperations.ts function foo
export async function foo(client: TestClientContext, options?: FooOptions): Promise<Uint8Array> {
  const path = parse("/default").expand({});
  const httpRequestOptions = {
    headers: {},
  };
  const response = await client.pathUnchecked(path).get(httpRequestOptions);

  if (typeof options?.operationOptions?.onResponse === "function") {
    options?.operationOptions?.onResponse(response);
  }
  if (
    +response.status === 200 &&
    response.headers["content-type"]?.split(";")[0].trim().toLowerCase() === "application/json"
  ) {
    return decodeBase64(response.body)!!;
  }
  throw createRestError(response);
}
```
