---
changeKind: fix
packages:
  - "@typespec/http"
---

Fix OAuth2 scopes being repeated in the authentication of an HTTP service once per operation, which also made `resolveAuthentication` quadratic in the number of operations.
