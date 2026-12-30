---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Use escaped double quotes instead of single quotes in the `test` script of the `library-ts` and `emitter-ts` templates, so that `npm test` in a scaffolded project runs the tests on Windows instead of finding none and passing.
