---
changeKind: feature
packages:
  - "@typespec/xml"
---

Validate XML names: `@Xml.name` now reports `invalid-xml-name` when the value is not a valid XML `Name`, and `@Xml.ns` reports `invalid-xml-prefix` when the prefix is not a valid `NCName`.
