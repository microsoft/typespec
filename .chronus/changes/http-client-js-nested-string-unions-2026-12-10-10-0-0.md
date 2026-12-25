---
changeKind: fix
packages:
  - "@typespec/http-client-js"
---

Fix serializers for an extensible union so values are transformed with the common supertype instead of the first variant. That includes a named union of string unions and a string scalar, which no longer fails to type-check, and recursive unions, whose serializers no longer call themselves or each other without end.
