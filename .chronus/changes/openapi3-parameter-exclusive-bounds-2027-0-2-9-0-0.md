---
changeKind: fix
packages:
  - "@typespec/openapi3"
---

Emit numeric `exclusiveMinimum` and `exclusiveMaximum` for parameters with `@minValueExclusive` or `@maxValueExclusive` in OpenAPI 3.1 and 3.2. They were written as the OpenAPI 3.0 booleans, which is not valid in those versions.
