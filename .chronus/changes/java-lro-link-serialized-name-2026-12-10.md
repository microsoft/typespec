---
changeKind: fix
packages:
  - "@typespec/http-client-java"
---

Use `SdkServiceResponseHeader.serializedName` from TCGC `0.75.0` directly for LRO `ResponseHeader` polling links instead of calling `getHeaderFieldName(..., __raw)`.
