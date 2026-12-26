---
changeKind: fix
packages:
  - "@typespec/compiler"
---

Fix the value of numeric literals with trailing zeros and a negative exponent (`250e-3` was read as `0.025`), with an explicit `+` sign (`+5.5` was read as `55`), and of small negative numbers. They could end up as `null` defaults or missing `@minValue`/`@maxValue` constraints.
