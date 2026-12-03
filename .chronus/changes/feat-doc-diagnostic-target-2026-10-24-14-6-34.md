---
changeKind: feature
packages:
  - "@typespec/compiler"
---

Add `DocData.sourceTarget` to report diagnostics at the source of documentation, including inherited documentation. The field is available through `getDocData`, `getReturnsDocData`, and `getErrorsDocData`.

```ts
const target = getDocData(program, type)?.sourceTarget ?? type;
context.reportDiagnostic({ target });
```
