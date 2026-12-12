# Should transform an extensible model union through its base model

## Typespec

```tsp
@service(#{ title: "Test Service" })
namespace Test;
model Base {
  name: string;
}
model Sub extends Base {
  extra: int32;
}
union U {
  Sub,
  Base,
}

@post
op modelUnion(@body body: U): NoContentResponse;
```

## Typescript

```ts src/models/internal/serializers.ts function jsonUToTransportTransform
export function jsonUToTransportTransform(input_?: U | null): any {
  if (!input_) {
    return input_ as any;
  }
  return jsonBaseToTransportTransform(input_);
}
```

```ts src/models/internal/serializers.ts function jsonUToApplicationTransform
export function jsonUToApplicationTransform(input_?: any): U {
  if (!input_) {
    return input_ as any;
  }
  return jsonBaseToApplicationTransform(input_);
}
```
