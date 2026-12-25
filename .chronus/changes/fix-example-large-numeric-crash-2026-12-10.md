---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix a compiler crash when a numeric value that cannot be represented as a JavaScript number (e.g. a large `int64` in `@example`) is passed to a decorator or function parameter that accepts `valueof unknown`, alone or in a union. The implementation now receives a `Numeric`, and a function can return it.
