---
changeKind: fix
packages:
  - "@typespec/http-server-js"
---

Ensure `createPolicyChain` returns a Promise so routers with global or route policies do not throw when `.catch()` is called on dispatch.
