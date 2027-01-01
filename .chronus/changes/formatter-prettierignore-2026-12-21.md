---
changeKind: feature
packages:
  - "@typespec/compiler"
---

The `tsp format` CLI now respects `.prettierignore` from the current working directory.

```bash
# .prettierignore
generated/

# Both commands skip files under generated/
tsp format "**/*.tsp"
tsp format --check "**/*.tsp"
```
