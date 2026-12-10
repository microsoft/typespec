---
changeKind: feature
packages:
  - "@typespec/http-client-java"
---

Include ARM provider namespaces and resource types in generated Java SDK metadata.

~~~json
{
  "resourceProviders": [
    {
      "providerNamespace": "Microsoft.Example",
      "apiVersion": "2026-01-01",
      "resourceTypes": ["widgets"]
    }
  ]
}
~~~
