---
changeKind: feature
packages:
  - "@typespec/compiler"
---

Use `fixedOrder: false` to match diagnostics in any order in compiler tests.

```ts
expectDiagnostics(diagnostics, [{ code: "first" }, { code: "second" }], {
  fixedOrder: false,
});
```
