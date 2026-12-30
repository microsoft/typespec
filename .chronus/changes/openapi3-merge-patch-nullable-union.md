---
changeKind: fix
packages:
  - "@typespec/openapi3"
---

Emit a separate null-only alternative for single-member nullable unions in OpenAPI 3.0 instead of setting `nullable: true` on an untyped `anyOf`/`oneOf` schema.
