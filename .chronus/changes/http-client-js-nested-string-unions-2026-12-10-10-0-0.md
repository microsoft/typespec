---
changeKind: fix
packages:
  - "@typespec/http-client-js"
---

Fix serializers for a named union that combines other string unions with a string scalar passing every value to the transform of the first variant, which did not type-check.
