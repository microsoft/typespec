---
changeKind: feature
packages:
  - "@typespec/compiler"
---

Add an experimental proof of concept for check-once conditional scopes behind the `scoped-decorators` feature flag. A `when` clause scopes metadata decorators (`auto dec` and opted-in `extern dec` such as `@doc`, `@summary`, `@tag`, and `@Scopes.name`) without mutating the canonical type graph or wire names. Scopes support concrete parent hierarchies via `@Scopes.parent`, override versus accumulate merge semantics, read-only `since`/`before` version predicates, fail-closed validation, and lightweight `ProgramView` access via `createProgramView` and `getName`.

```tsp
enum Clients { csharp, @Scopes.parent(Clients.csharp) provisioning, python }
@Scopes.name("CsharpWidget") when Clients.csharp
@Scopes.name("ProvisioningWidget") when Clients.provisioning
model Widget {
  @Scopes.name("UserId") when Clients.csharp
  user_id: string;
}
```
