---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix `normalizePath` and `resolvePath` turning relative paths such as `.//models` into absolute paths.
