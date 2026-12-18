---
changeKind: fix
packages:
  - "@typespec/http-client-python"
---

Stop crashing with `IndexError` when a TypeSpec program has nothing to generate, such as a service with only an empty interface. The emitter now reports only the `no-sdk-clients` warning and writes no files.
