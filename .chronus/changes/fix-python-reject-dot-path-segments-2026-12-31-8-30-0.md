---
changeKind: fix
packages:
  - "@typespec/http-client-python"
---

Raise `ValueError` when a path parameter value is exactly `.` or `..`. HTTP clients remove these segments from the URL, so the request could reach a different resource than the one the caller named.
