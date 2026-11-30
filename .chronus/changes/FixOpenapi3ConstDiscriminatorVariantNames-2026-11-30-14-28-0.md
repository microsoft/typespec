---
changeKind: fix
packages:
  - "@typespec/openapi3"
---

`tsp-openapi3` now names discriminated union variants from the discriminator property's `const` value when there is no explicit mapping and no single-value `enum`.
