---
changeKind: fix
packages:
  - "@typespec/http-client-js"
---

Make the client `credential` parameter optional when `NoAuth` is part of the `@useAuth` union (e.g. `BearerAuth | NoAuth`) of every operation the client exposes, so anonymous clients no longer need a credential.
