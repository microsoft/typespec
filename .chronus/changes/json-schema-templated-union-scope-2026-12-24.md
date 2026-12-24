---
changeKind: fix
packages:
  - "@typespec/json-schema"
---

Fix crash when emitting a named instantiation of a templated union, such as `Result<string>`.
