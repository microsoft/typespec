---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Report `augment-decorator-target` when an augment decorator targets a template parameter (e.g. `@@doc(Bar.a::type, "...")` where `a: T` comes from `model Bar is Test<Foo>`). Previously the decorator was silently dropped.
