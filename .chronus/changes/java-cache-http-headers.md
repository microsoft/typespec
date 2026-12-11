---
changeKind: fix
packages:
  - "@typespec/http-client-java"
---

Cache fixed HTTP header names in a generated namespace-specific constants class so Java client calls no longer resolve those names on every request.
