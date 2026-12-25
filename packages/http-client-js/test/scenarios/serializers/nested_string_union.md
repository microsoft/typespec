# Should not use a single variant transform for a union of strings

## Typespec

```tsp
@service(#{ title: "Test Service" })
namespace Test;
union A {
  a1: "a=1",
  a2: "a=2",
}
union B {
  b1: "b=1",
  b2: "b=2",
}
@pattern("^t=.+$")
scalar T extends string;
union AB {
  A,
  T,
  B,
}

@post
op nestedUnion(@body body: AB): NoContentResponse;
```

## Typescript

```ts src/models/internal/serializers.ts function jsonAbToTransportTransform
export function jsonAbToTransportTransform(input_?: Ab | null): any {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```

```ts src/models/internal/serializers.ts function jsonAbToApplicationTransform
export function jsonAbToApplicationTransform(input_?: any): Ab {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```
