# Should emit a passthrough for a recursive union

## Typespec

```tsp
@service(#{ title: "Test Service" })
namespace Test;
union Loop {
  text: string,
  self: Loop,
}
model Wrapper {
  loop: Loop;
}

@post
op recursiveUnion(@body body: Wrapper): NoContentResponse;
```

## Typescript

```ts src/models/internal/serializers.ts function jsonLoopToTransportTransform
export function jsonLoopToTransportTransform(input_?: Loop | null): any {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```

```ts src/models/internal/serializers.ts function jsonLoopToApplicationTransform
export function jsonLoopToApplicationTransform(input_?: any): Loop {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```
