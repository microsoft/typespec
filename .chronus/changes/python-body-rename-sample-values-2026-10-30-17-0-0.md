---
changeKind: fix
packages:
  - "@typespec/http-client-python"
---

Keep REST example values in generated samples when a request body parameter is renamed only for the client (for example with `@clientName`). The body's wire name now stays the REST name, so sample generation finds the example values instead of falling back to placeholders.
