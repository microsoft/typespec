---
changeKind: fix
packages:
  - "@typespec/json-schema"
---

Report an `inline-cycle` diagnostic instead of crashing when a model expression references itself.
