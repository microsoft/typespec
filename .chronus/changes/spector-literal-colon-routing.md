---
changeKind: feature
packages:
  - "@typespec/spector"
  - "@typespec/spec-api"
---

Add `uriMode: "literal"` to match exact mock API paths without changing default Express patterns or outgoing server-test URLs. This prevents `/translations:start` from capturing `/translations:start-with-path` when both endpoints opt in.

```ts
{
  kind: "MockApiDefinition",
  method: "post",
  uri: "/translations:start",
  uriMode: "literal",
  response: { status: 202 },
}
```
