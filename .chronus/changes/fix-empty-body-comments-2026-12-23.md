---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Keep comments inside an empty enum body and an empty `interface ... extends` body when formatting, instead of moving them after the declaration.
