# Should transform an extensible numeric union through its supertype

## Typespec

```tsp
@service(#{ title: "Test Service" })
namespace Test;
union N1 {
  a: 1,
  b: 2,
}
union N {
  N1,
  int32,
}

@post
op numericUnion(@body body: N): NoContentResponse;
```

## Typescript

```ts src/models/internal/serializers.ts function jsonNToTransportTransform
export function jsonNToTransportTransform(input_?: N | null): any {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```

```ts src/models/internal/serializers.ts function jsonNToApplicationTransform
export function jsonNToApplicationTransform(input_?: any): N {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```
