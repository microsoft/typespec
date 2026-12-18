# Request with a form URL encoded body

A request whose content type is `application/x-www-form-urlencoded` sends a URL encoded body

## TypeSpec

```tsp
@service(#{ title: "Widget Service" })
namespace DemoService;

model Widget {
  name: string;
  qty: int32;
}

@route("/widgets")
interface Widgets {
  @post create(@header contentType: "application/x-www-form-urlencoded", @body body: Widget): void;
}
```

## TypeScript

### Operations

The serialized body is URL encoded before it is sent

```ts src/api/widgetsClient/widgetsClientOperations.ts function create
export async function create(
  client: WidgetsClientContext,
  body: Widget,
  options?: CreateOptions,
): Promise<void> {
  const path = parse("/widgets").expand({});
  const httpRequestOptions = {
    headers: {
      "content-type": options?.contentType ?? "application/x-www-form-urlencoded",
    },
    body: encodeFormUrlEncoded(jsonWidgetToTransportTransform(body)),
  };
  const response = await client.pathUnchecked(path).post(httpRequestOptions);

  if (typeof options?.operationOptions?.onResponse === "function") {
    options?.operationOptions?.onResponse(response);
  }
  if (+response.status === 204 && !response.body) {
    return;
  }
  throw createRestError(response);
}
```

### Helpers

Missing values are skipped, array items repeat the key and nested objects are sent as JSON

```ts src/helpers/form-url-encoded-helpers.ts function encodeFormUrlEncoded
export function encodeFormUrlEncoded(body: unknown): string | undefined {
  if (body === undefined || body === null) {
    return undefined;
  }
  if (typeof body === "string") {
    return body;
  }

  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(JSON.parse(JSON.stringify(body)))) {
    for (const item of Array.isArray(value) ? value : [value]) {
      if (item !== null) {
        params.append(key, typeof item === "object" ? JSON.stringify(item) : String(item));
      }
    }
  }
  return params.toString();
}
```
