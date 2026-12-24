---
changeKind: fix
packages:
  - "@typespec/compiler"
---

[formatter] Fix the blank line and extra indent printed for a long union used as a decorator or function argument. With a comment above the union, a second blank line was added when the file was formatted again.
