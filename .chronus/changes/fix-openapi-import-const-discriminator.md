---
changeKind: fix
packages:
  - "@typespec/compiler"
  - "@typespec/openapi3"
---

Use OpenAPI string `const` discriminator values to name imported TypeSpec union variants when there is no explicit mapping. Preserve OpenAPI 3.2 default mappings and keep empty union variant names quoted when formatting TypeSpec.
