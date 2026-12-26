---
changeKind: internal
packages:
  - "@typespec/compiler"
---

Load CLI command implementations on demand so `tsp` no longer loads every command (and its dependencies) at startup.
