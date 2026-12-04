---
changeKind: feature
packages:
  - "@typespec/emitter-framework"
---

Resolve emitted declaration and member names through `$.type.getName(...)` in C#, TypeScript, and Python components so `<Output program={view}>` automatically picks up scoped `@Scopes.name` overrides while preserving canonical wire names.

```tsx
const view = createProgramView(program, ["Clients.csharp"]);
<Output program={view}>
  <ClassDeclaration type={Widget} jsonAttributes />
</Output>;
```
