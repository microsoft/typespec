---
changeKind: feature
packages:
  - "@typespec/playground-website"
  - "@typespec/samples"
---

Explore conditional scopes with per-axis controls (including concrete parent scopes), resolved `@Scopes.name` versus wire names, docs, tags, and versioning projections in a single compile pass.

```tsp
enum Clients { csharp, @Scopes.parent(Clients.csharp) provisioning, python }
@Scopes.name("CsharpWidget") when Clients.csharp
model Widget {
  @Scopes.name("UserId") when Clients.csharp
  user_id: string;
}
```
