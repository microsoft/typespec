---
changeKind: fix
packages:
  - "@typespec/http-specs"
---

Parameterize the version segment in the `versioning/madeOptional` mock API route so `v1` and `v2` client requests both match after literal colon escaping.
