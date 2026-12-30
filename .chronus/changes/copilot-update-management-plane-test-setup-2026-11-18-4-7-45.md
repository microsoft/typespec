---
changeKind: fix
packages:
  - "@typespec/http-client-python"
---

Use the shared ignore_api_version helper in generated management-plane recorded-test setup. Requires devtools_testutils with Azure/azure-sdk-for-python#50466; data-plane setup is unchanged.