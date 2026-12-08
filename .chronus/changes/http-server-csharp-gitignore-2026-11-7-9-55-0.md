---
changeKind: fix
packages:
  - "@typespec/http-server-csharp"
---

Emit a `.gitignore` with `bin/` and `obj/` alongside the project files, so .NET build output isn't committed when the project is generated. An existing `.gitignore` is not replaced, even with the `overwrite` option.
