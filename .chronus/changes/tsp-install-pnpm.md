---
changeKind: feature
packages:
  - "@typespec/compiler"
---

Teach `tsp install` to use pnpm when `packageManager` or `devEngines.packageManager` in `package.json` specifies it. For example:

```json
{
  "packageManager": "pnpm@12.26.0"
}
```
