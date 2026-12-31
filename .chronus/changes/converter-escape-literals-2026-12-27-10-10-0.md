---
changeKind: fix
packages:
  - "@typespec/openapi3"
---

[converter] Escape `${` in `const` and `enum` values, which was turned into a string interpolation.
