---
changeKind: fix
packages:
  - "@typespec/openapi3"
---

[converter] Keep the properties of component object schemas with `nullable: true`, which were converted to a union that only contained `null`.
