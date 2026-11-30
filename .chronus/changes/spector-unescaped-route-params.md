---
changeKind: feature
packages:
  - "@typespec/spector"
---

`validate-mock-apis` reports mock api uris with an unescaped `:` inside a path segment, which Express treats as a parameter. Escape literal colons as `\\:`.
