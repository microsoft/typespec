---
changeKind: fix
packages:
  - "@typespec/json-schema"
  - "@typespec/openapi"
---

Emit `null` for a numeric extension value that cannot be represented as a JavaScript number (e.g. `@extension("x-id", 123456789123456789)`) instead of crashing the compiler.
