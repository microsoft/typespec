---
changeKind: fix
packages:
  - "@typespec/compiler"
---

[formatter] Fix a crash when a comment is between a member name and its value, such as `bar: // comment` in a model property, operation parameter, enum member, union variant or object literal property.
