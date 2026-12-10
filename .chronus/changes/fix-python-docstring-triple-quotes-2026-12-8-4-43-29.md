---
changeKind: fix
packages:
  - "@typespec/http-client-python"
---

Escape triple quotes in generated Python docstrings for client, model, and operation descriptions. Descriptions containing `"""` are now routed through the existing `wrap_docstring_content` helper so the generated docstrings stay valid Python.
