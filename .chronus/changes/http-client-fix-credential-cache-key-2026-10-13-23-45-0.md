---
changeKind: fix
packages:
  - "@typespec/http-client"
---

Fix the synthetic `credential` parameter mixing up auth schemes of the same type. `@useAuth(BearerAuth | BasicAuth)` now reports both schemes, clients using `BearerAuth` and `BasicAuth` no longer share a constructor, and the parameter is no longer reused across programs or different `OAuth2Auth` and `ApiKeyAuth` configurations.
