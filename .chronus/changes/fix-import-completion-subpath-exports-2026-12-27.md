---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Suggest library sub-path exports, such as `@typespec/http/streams`, when completing an `import`. Libraries that define `exports` without `tspMain` are now suggested too.
