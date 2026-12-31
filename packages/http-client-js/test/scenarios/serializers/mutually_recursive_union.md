# Should emit a passthrough for mutually recursive unions of strings

## Typespec

```tsp
@service(#{ title: "Test Service" })
namespace Test;
union A {
  x: "x",
  b: B,
}
union B {
  y: "y",
  a: A,
}
model Wrapper {
  a: A;
}

@post
op mutuallyRecursiveUnion(@body body: Wrapper): NoContentResponse;
```

## Typescript

```ts src/models/internal/serializers.ts function jsonAToTransportTransform
export function jsonAToTransportTransform(input_?: A | null): any {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```

```ts src/models/internal/serializers.ts function jsonAToApplicationTransform
export function jsonAToApplicationTransform(input_?: any): A {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```

```ts src/models/internal/serializers.ts function jsonBToTransportTransform
export function jsonBToTransportTransform(input_?: B | null): any {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```

```ts src/models/internal/serializers.ts function jsonBToApplicationTransform
export function jsonBToApplicationTransform(input_?: any): B {
  if (!input_) {
    return input_ as any;
  }
  return input_;
}
```

# Should transform mutually recursive unions through their shared base model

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
union A {
  b: B,
  base: Base,
}
union B {
  a: A,
  `sub`: Sub,
}
model Wrapper {
  a: A;
}

@post
op mutuallyRecursiveModelUnion(@body body: Wrapper): NoContentResponse;
```

## Typescript

```ts src/models/internal/serializers.ts function jsonAToTransportTransform
export function jsonAToTransportTransform(input_?: A | null): any {
  if (!input_) {
    return input_ as any;
  }
  return jsonBaseToTransportTransform(input_);
}
```

```ts src/models/internal/serializers.ts function jsonAToApplicationTransform
export function jsonAToApplicationTransform(input_?: any): A {
  if (!input_) {
    return input_ as any;
  }
  return jsonBaseToApplicationTransform(input_);
}
```

```ts src/models/internal/serializers.ts function jsonBToTransportTransform
export function jsonBToTransportTransform(input_?: B | null): any {
  if (!input_) {
    return input_ as any;
  }
  return jsonBaseToTransportTransform(input_);
}
```

```ts src/models/internal/serializers.ts function jsonBToApplicationTransform
export function jsonBToApplicationTransform(input_?: any): B {
  if (!input_) {
    return input_ as any;
  }
  return jsonBaseToApplicationTransform(input_);
}
```
