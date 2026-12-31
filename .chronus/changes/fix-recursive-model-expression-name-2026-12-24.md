---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix stack overflow when getting the type name of a model expression that references itself.
