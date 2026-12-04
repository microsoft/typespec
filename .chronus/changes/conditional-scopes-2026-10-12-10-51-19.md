---
changeKind: feature
packages:
  - "@typespec/versioning"
---

Register service versions as ordered experimental scope axes so read-only `when since(Versions.v2)` and `before(...)` predicates compose with `@versioned` projections, with dependency versions implied by the root service and pinned `@useDependency` versions respected.

```ts
import { getName } from "@typespec/compiler";
import { createProgramView } from "@typespec/compiler/experimental";
const view = createProgramView(program, ["Service.Versions.v2", "Clients.provisioning"]);
const name = getName(view, widget);
```
