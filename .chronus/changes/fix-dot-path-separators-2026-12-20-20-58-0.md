---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Preserve the root when `normalizePath` and `resolvePath` handle relative paths such as `.//models` and Windows device paths such as `//./pipe/x`.
