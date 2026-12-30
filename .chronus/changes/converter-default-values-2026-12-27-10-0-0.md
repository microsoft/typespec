---
changeKind: fix
packages:
  - "@typespec/openapi3"
---

[converter] Keep `0`, `false` and `""` default values, use scalar constructors such as `utcDateTime.fromISO` for date and time defaults, and stop writing defaults on types, which generated invalid TypeSpec.
