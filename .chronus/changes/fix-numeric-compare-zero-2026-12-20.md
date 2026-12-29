---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix `Numeric` comparison reporting that small positive values such as `0.01` are less than `0`.
