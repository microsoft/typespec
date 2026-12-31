---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix `getTypeName` and `getEntityName` eliding a model expression as `{ ... }` when called from a `namespaceFilter` while that expression is being formatted. Function type parameters and return types, `valueof` constraints and enum values now also respect the options passed (`namespaceFilter`, `printable`, `nameOnly`).
