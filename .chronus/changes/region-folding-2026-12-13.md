---
changeKind: feature
packages:
  - "@typespec/compiler"
---

Fold `//#region` / `//#endregion` comment markers in the language server, including nested regions.

```tsp
//#region Pets
model Pet {
  name: string;
}

model Owner {
  pets: Pet[];
}
//#endregion
```
