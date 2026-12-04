---
changeKind: fix
packages:
  - "@typespec/compiler"
---

When several doc comments precede a declaration, only the last one is used, like in TypeScript. Previously their text was concatenated (`/** one */ /** two */` gave `onetwo`) and `@param`/`@prop`/`@returns`/`@errors` tags were merged across them.
