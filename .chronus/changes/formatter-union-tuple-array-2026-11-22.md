---
changeKind: fix
packages:
  - "@typespec/compiler"
---

[formatter] Fix the blank line and extra indent printed for a long union inside a tuple or array literal. With a comment above the union, a second blank line was added when the file was formatted again.
