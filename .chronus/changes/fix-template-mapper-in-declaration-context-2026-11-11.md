---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix a stack overflow when a model that extends a template with itself as argument is first reached while a template instance is checked
