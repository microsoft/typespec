---
changeKind: fix
packages:
  - "@typespec/spector"
---

Escape literal mid-segment colons (such as `/translations:start`) when registering Express mock API routes unless the parameter name is declared in `request.pathParams`.
