---
changeKind: feature
packages:
  - "@typespec/http-client-python"
---

Generate Python clients that select paired Azure service endpoints and OAuth scopes from `@azureServiceConfigurations`. Clients support explicit endpoint and audience overrides while preserving the existing constructor for services with fewer than two configurations.

```python
client = ExampleClient(credential, service_configuration="government")
```
