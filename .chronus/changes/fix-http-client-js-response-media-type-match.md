---
changeKind: fix
packages:
  - "@typespec/http-client-js"
---

Select the response branch by comparing the `content-type` media type exactly and case-insensitively, ignoring parameters, instead of substring matching. A response such as `application/json-patch+json` is no longer handled by the `application/json` branch.
