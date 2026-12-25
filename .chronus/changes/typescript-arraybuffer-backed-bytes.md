---
changeKind: fix
packages:
  - "@typespec/emitter-framework"
  - "@typespec/http-client-js"
---

Emit `Uint8Array<ArrayBuffer>` for TypeSpec bytes in TypeScript so generated values can be passed to APIs such as `fetch`. The generated type uses syntax supported by TypeScript 5.7 and later.
