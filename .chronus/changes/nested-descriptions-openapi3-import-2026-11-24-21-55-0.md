---
changeKind: fix
packages:
  - "@typespec/openapi3"
---

[converter] Import the descriptions of properties in nested inline objects as doc comments. A default inside a multipart part no longer cuts off the rest of its type, a default of array items or `additionalProperties` no longer produces invalid TypeSpec, and a description with an unclosed code span is imported with `@doc`.
