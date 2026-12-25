# Handles a bearer authentication scheme combined with NoAuth

This test validates that the emitter makes the credential optional when `NoAuth` is part of the `@useAuth` union.

## Typespec

The spec contains a service that accepts either a Bearer token or anonymous requests

```tsp
@service(#{ title: "Test Service" })
@useAuth(BearerAuth | NoAuth)
namespace Test;

@route("/valid")
@get
op valid(): NoContentResponse;
```

## TypeScript

### Client

The client signature should include an optional positional parameter for credential

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  constructor(endpoint: string, credential?: BearerTokenCredential, options?: TestClientOptions) {
    this.#context = createTestClientContext(endpoint, credential, options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
}
```

### ClientContext

The client context should accept an optional credential. When none is provided the runtime does not install an authentication policy, so no Authorization header is sent

```ts src/api/testClientContext.ts function createTestClientContext
export function createTestClientContext(
  endpoint: string,
  credential?: BearerTokenCredential,
  options?: TestClientOptions,
): TestClientContext {
  const params: Record<string, any> = {
    endpoint: endpoint,
  };
  const resolvedEndpoint = "{endpoint}".replace(/{([^}]+)}/g, (_, key) =>
    key in params
      ? String(params[key])
      : (() => {
          throw new Error(`Missing parameter: ${key}`);
        })(),
  );
  return getClient(resolvedEndpoint, {
    ...options,
    credential,
    authSchemes: [
      {
        kind: "http",
        scheme: "bearer",
      },
    ],
  });
}
```

# Makes the credential optional when every operation overrides the service auth with NoAuth

This test validates that an operation-level `@useAuth` replaces the service default when deciding whether the credential is optional. The service requires a Bearer token, but its only operation also accepts anonymous requests.

## Typespec

```tsp
@service(#{ title: "Test Service" })
@useAuth(BearerAuth)
namespace Test;

@route("/valid")
@get
@useAuth(BearerAuth | NoAuth)
op valid(): NoContentResponse;
```

## TypeScript

### Client

The client signature should include an optional positional parameter for credential

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  constructor(endpoint: string, credential?: BearerTokenCredential, options?: TestClientOptions) {
    this.#context = createTestClientContext(endpoint, credential, options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
}
```

# Keeps the credential required when only some operations allow NoAuth

This test validates that the credential stays required when one operation inherits the service auth and another overrides it with a union that includes `NoAuth`.

## Typespec

```tsp
@service(#{ title: "Test Service" })
@useAuth(BearerAuth)
namespace Test;

@route("/valid")
@get
op valid(): NoContentResponse;

@route("/anonymous")
@get
@useAuth(BearerAuth | NoAuth)
op anonymous(): NoContentResponse;
```

## TypeScript

### Client

The client signature should include a required positional parameter for credential

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  constructor(endpoint: string, credential: BearerTokenCredential, options?: TestClientOptions) {
    this.#context = createTestClientContext(endpoint, credential, options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
  async anonymous(options?: AnonymousOptions) {
    return anonymous(this.#context, options);
  }
}
```

# Keeps an optional server parameter named credential in the options bag

This test validates that only the auth credential stays positional when optional. A service with no auth whose `@server` template has an optional `credential` URL parameter should keep the `(options?)` constructor and read the parameter from the options bag.

## Typespec

```tsp
@service(#{ title: "Test Service" })
@server(
  "http://localhost:3000/{credential}",
  "Test server with an optional parameter named credential.",
  {
    credential?: string = "anonymous",
  }
)
namespace Test;

@route("/valid")
@get
op valid(): NoContentResponse;
```

## TypeScript

### Client

The client constructor should only take the options bag

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  constructor(options?: TestClientOptions) {
    this.#context = createTestClientContext(options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
}
```

### ClientContext

The client context should read the parameter from the options bag and fall back to its default

```ts src/api/testClientContext.ts function createTestClientContext
export function createTestClientContext(options?: TestClientOptions): TestClientContext {
  const params: Record<string, any> = {
    credential: options?.credential ?? "anonymous",
  };
  const resolvedEndpoint = "http://localhost:3000/{credential}".replace(/{([^}]+)}/g, (_, key) =>
    key in params
      ? String(params[key])
      : (() => {
          throw new Error(`Missing parameter: ${key}`);
        })(),
  );
  return getClient(resolvedEndpoint, {
    ...options,
  });
}
```

# Ignores nested sub clients that are not attached to the parent client

This test validates that only the operations a client can reach decide whether its credential is optional. The nested namespace overrides the auth with `BearerAuth`, so its client has a different constructor and is not attached to the parent client. Its operation must not make the parent's credential required.

## Typespec

```tsp
@service(#{ title: "Test Service" })
@useAuth(BearerAuth | NoAuth)
namespace Test;

@route("/valid")
@get
op valid(): NoContentResponse;

@useAuth(BearerAuth)
@route("/sub")
namespace Sub {
  @get
  op put(): NoContentResponse;
}
```

## TypeScript

### Client

The parent client signature should include an optional positional parameter for credential

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  constructor(endpoint: string, credential?: BearerTokenCredential, options?: TestClientOptions) {
    this.#context = createTestClientContext(endpoint, credential, options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
}
```

The sub client signature should include a required positional parameter for credential

```ts src/testClient.ts class SubClient
export class SubClient {
  #context: SubClientContext;
  constructor(endpoint: string, credential: BearerTokenCredential, options?: SubClientOptions) {
    this.#context = createSubClientContext(endpoint, credential, options);
  }
  async put(options?: PutOptions) {
    return put(this.#context, options);
  }
}
```

# Keeps the credential required when an attached sub client requires it

This test validates that the operations of an attached sub client also decide whether the parent's credential is optional. Both namespaces accept `BearerAuth | NoAuth`, so the sub client shares the parent's constructor, but its only operation overrides the auth with `BearerAuth`.

## Typespec

```tsp
@service(#{ title: "Test Service" })
@useAuth(BearerAuth | NoAuth)
namespace Test;

@route("/valid")
@get
op valid(): NoContentResponse;

@useAuth(BearerAuth | NoAuth)
@route("/sub")
namespace Sub {
  @get
  @useAuth(BearerAuth)
  op put(): NoContentResponse;
}
```

## TypeScript

### Client

The parent client signature should include a required positional parameter for credential

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  subClient: SubClient;
  constructor(endpoint: string, credential: BearerTokenCredential, options?: TestClientOptions) {
    this.#context = createTestClientContext(endpoint, credential, options);
    this.subClient = new SubClient(endpoint, credential, options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
}
```

# Keeps the credential required when an attached sub client without operations requires it

This test validates that an attached sub client without operations of its own falls back to its namespace auth, and that the parent's credential stays required when that sub client requires one. The parent's operation accepts anonymous requests. `Sub` requires a Bearer token but has no operations, and its nested `Inner` namespace only accepts anonymous requests, so `Inner` gets its own constructor while `Sub` shares the parent's. The parent passes its credential to `Sub`, so the credential must not be optional there.

## Typespec

```tsp
@service(#{ title: "Test Service" })
@useAuth(BearerAuth | NoAuth)
namespace Test;

@route("/valid")
@get
op valid(): NoContentResponse;

@useAuth(BearerAuth)
@route("/sub")
namespace Sub {
  @useAuth(NoAuth)
  @route("/inner")
  namespace Inner {
    @get
    op get(): NoContentResponse;
  }
}
```

## TypeScript

### Client

The parent client signature should include a required positional parameter for credential

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  subClient: SubClient;
  constructor(endpoint: string, credential: BearerTokenCredential, options?: TestClientOptions) {
    this.#context = createTestClientContext(endpoint, credential, options);
    this.subClient = new SubClient(endpoint, credential, options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
}
```

The sub client signature should include a required positional parameter for credential

```ts src/testClient.ts class SubClient
export class SubClient {
  constructor(endpoint: string, credential: BearerTokenCredential, options?: SubClientOptions) {}
}
```

# Omits the credential when every scheme is a no-auth scheme

This test validates that the emitter does not add a credential parameter when the service uses more than one no-auth scheme, such as `NoAuth` on the namespace and a custom no-auth model on an operation.

## Typespec

```tsp
@service(#{ title: "Test Service" })
@useAuth(NoAuth)
namespace Test;

model AnonymousAuth {
  type: AuthType.noAuth;
}

@route("/valid")
@get
op valid(): NoContentResponse;

@route("/anonymous")
@get
@useAuth(AnonymousAuth)
op anonymous(): NoContentResponse;
```

## TypeScript

### Client

The client signature should not include a credential parameter

```ts src/testClient.ts class TestClient
export class TestClient {
  #context: TestClientContext;
  constructor(endpoint: string, options?: TestClientOptions) {
    this.#context = createTestClientContext(endpoint, options);
  }
  async valid(options?: ValidOptions) {
    return valid(this.#context, options);
  }
  async anonymous(options?: AnonymousOptions) {
    return anonymous(this.#context, options);
  }
}
```

### ClientContext

The client context should not accept or forward a credential

```ts src/api/testClientContext.ts function createTestClientContext
export function createTestClientContext(
  endpoint: string,
  options?: TestClientOptions,
): TestClientContext {
  const params: Record<string, any> = {
    endpoint: endpoint,
  };
  const resolvedEndpoint = "{endpoint}".replace(/{([^}]+)}/g, (_, key) =>
    key in params
      ? String(params[key])
      : (() => {
          throw new Error(`Missing parameter: ${key}`);
        })(),
  );
  return getClient(resolvedEndpoint, {
    ...options,
  });
}
```
