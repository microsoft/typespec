---
changeKind: feature
packages:
  - "@typespec/http-client-java"
---

Support boolean values encoded as strings in Java clients.

```tsp
model Settings {
  @encode(string)
  enabled: boolean;
}
```
