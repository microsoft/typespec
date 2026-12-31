---
changeKind: feature
packages:
  - "@typespec/compiler"
---

Syntax highlight TypeSpec source in the diagnostic preview shown by `tsp compile` (keywords, decorators, directives, strings, numbers, and comments), and color the gutter and the `^` marker.

For example, the preview for this unknown type highlights `model` and underlines `Missing`:

```typespec
model Pet { owner: Missing; }
```
