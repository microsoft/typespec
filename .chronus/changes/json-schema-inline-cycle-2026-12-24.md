---
changeKind: fix
packages:
  - "@typespec/json-schema"
---

Report an `inline-cycle` diagnostic instead of crashing when a model expression references itself, and do not write schemas when there are errors.
