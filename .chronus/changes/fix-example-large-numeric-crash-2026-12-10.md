---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix a compiler crash when a numeric value that cannot be represented as a JavaScript number (e.g. a large `int64` in `@example`) is passed to a `valueof unknown` decorator parameter. The decorator now receives a `Numeric`.
