---
changeKind: fix
packages:
  - "@typespec/http-client-python"
---

Escape wire names in the generated dictionary literals for spread JSON bodies and multipart form data, so a wire name containing quotes, backslashes or control characters produces valid Python.
