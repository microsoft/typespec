# Bounded post-writing reduction: draft checkpoint

This experimental alternative for [#12454](https://github.com/microsoft/typespec/issues/12454) uses Roslyn syntax and semantic APIs **after writing**, without the general `Simplifier.ReduceAsync` engine on the bounded route. It deliberately does not implement the issue's original pre-emission preparation architecture.

The workspace captures `TYPESPEC_BOUNDED_POST_REDUCTION=true` at construction. The default and custom-rewriter routes remain unchanged; `disable-roslyn-reduce` remains authoritative. Unsupported cases retain their spelling, including zero-edit documents: there is no native Simplifier fallback on the bounded route. This is not default activation or complete replacement.

## Task status

- **Task 02: complete for the bounded normal-import scalar-field behavior.** Existing unused normal imports can be activated only when actual unsuppressed Hidden CS8019 proves the permitted diagnostic change. Warnings/errors, suppression and unknown reporting policies, unsupported import environments, and binding ambiguities retain the qualified spelling. No import is added, removed or reordered. Task02 does not grant activation to other declaration roles; the separately described adopted Task03 body profile has its own occurrence-scoped permission.
- **Task 03: complete under scoped R1–R4 for this post-writing alternative.** This checkpoint restores the adopted original body-only positive/retention outcomes and supplies the post-writing equivalents of scoped R1–R4 below. It does not complete the original broader source-observation roadmap.
- **Task 04: partially implemented, further expansion paused.** Existing bounded declaration roles and direct field/property arrays/nullable types remain, but the complete ordinary-role/construction inventory is not implemented.
- **Tasks 05–18: not claimed complete; Task 19's complete-replacement gate remains open.**

Task 02 was reproduced before its production fix (seven missing positives), then passed 403 focused tests, Core 3649, ClientModel 2820, official unfiltered default generation of 85 models with four dist/artifact DLL matches, and eleven complete independent static review partitions. Exact original unused-import fixtures were preserved as required positives; generic no-fallback and captured-flag replacement controls were verified against used-only behavior before activation was restored.

## Scoped Task 03 completion contract

The historical [scoped checklist](https://github.com/live1206/typespec/blob/674e6ca75851acab5e4289e4034878664b102264/packages/http-client-csharp/docs/pre-emission-task03-checklist.md) defines R1–R4, not implementation of every later family. This document adapts that scoped contract to the user-selected post-writing architecture. It does not claim that writer-specific preparation, callback replay prevention, canonical IR identities or sticky pre-emission fallback were ported.

### R1 — Acceptance and bounded benefit

`Task03SourceObservationAcceptanceTests` preserves the original body-only, zero-field `Clock` shape, actual physical support source, private helper inventory, and `M(object value)` body:

```csharp
global::System.Exception seed = default;
return Pass(typeof(global::System.Exception));
```

The actual private instance `Pass(object)` case must shorten both names. The actual private static `Capture(object, [CallerArgumentExpression("value")] string text = "")` case must shorten the independent seed but retain the exact observed `typeof(global::System.Exception)` argument and runtime string. Equal-looking operands are also tested together in both method orders; safe and observed occurrences cannot contaminate one another.

Both before/after compiler, selected-operation and runtime oracles execute before the desired spelling assertion. They require the actual `System.Exception` seed/operand symbols, default-value operation, selected private ordinary helper and argument conversions, the actual implicit caller-argument constant, successful emission, and reflection results. A retained spelling is not accepted as a substitute for a missing positive.

The identified representative corpus is **four bounded Clock fixtures**, not an SDK corpus: two original variants and both mixed-method orders, with four additional physical support documents. The tests record actual before-native-Simplifier output counts for six methods: twelve seed/operand candidate names, six shortened seeds, three shortened unobserved operands, and three retained observed operands. Final execution reconciled all four identified test records against the independent live-output channel: nine actual reductions, with no duplicate test counted. These are bounded behavioral counts, not passing-test totals, SDK coverage or performance evidence.

Implementation cost is one cohesive `ReturnTypeOfBodyReductionRule` and one coordinator invocation; it reuses the existing exact-name/import proofs. No general source-equivalence engine, overload resolver, compiler host, framework-wide permission object or callback lifecycle was introduced. The next consumer after this checkpoint and draft PR is Task 04; it must justify any additional profile separately.

### R2 — Shared facts and permission boundary

- Workspace processing reacquires the current root and semantic model after member removal. All selectors bind that same immutable snapshot and install one disjoint edit batch. Imports are never modified by the reducer.
- The adopted body profile is an ordinary member-class method with a nongeneric object-returning, one-object-parameter caller, exactly one ordinary default-initialized local followed by a direct identifier helper invocation with one unnamed, non-ref `typeof` argument of the same type.
- The actual invocation operation must select an ordinary nongeneric private helper in the same containing type, with the expected first object parameter and explicit argument mapping. Intended method names do not establish selection.
- The seed lies outside captured argument text and has independent permission. An existing used-import local edit is reused rather than overwritten or duplicated.
- Operand shortening requires an actual single required object parameter, object return, no parameter/method/return attributes, partial-method uncertainty or ref return, and exactly one operation argument. CAE, additional implicit arguments and unknown contracts retain the operand. The direct return-call boundary excludes an enclosing captured argument; nested lambdas/local functions do not acquire this profile.
- Existing exact target/speculative binding, genuine `global::`, nongeneric/top-level shape, alias, annotation/trivia, directive, source-kind, current-tree, import-policy and namespace-identity checks remain. Import activation is requested only for the adopted profile's selected occurrences, not every local or every `typeof` expression.
- Unavailable selection/source facts are not cleared flags. This is finite current-compilation authority, not arbitrary source-observer, source-generator, complete-consumer or all-TFM certification.

`Task03SourceObservationSafetyTests` checks actual selected CAE overloads versus unselected observing overloads, unknown contracts, already-used-import composition, mismatched types, unsupported initializers/generic callers/callees, captured lambda text, local functions, diagnostic policies, aliases, directives, trivia and independent opaque annotations. Public workspace tests check safe/observed output, custom routing and exact disabled output. Existing local/constructor/method/event corpora retain their actual caller-argument constants and selected-operation checks.

### R3 — Validation and review receipt

- Original Task 03 baseline: three genuine spelling failures, after actual binding/capture/emission/runtime oracles passed.
- First implementation: 406/406 focused tests passed; expanded boundary/routing checkpoint: 432/432 passed.
- Final reverse-order/count/diagnostic controls passed 433/433 focused tests. Full Core passed 3679/3679; ClientModel passed 2820/2820. Official unfiltered default generation produced 85 models with four dist/artifact DLL matches. The initial counter parser stopped after the successful focused run because VSTest duplicated live output in per-test blocks; identified-record reconciliation verified both channels without repeating unchanged tests.
- Cop passed on the final source after mechanical brace corrections. The full 433/Core3679/Client2820/default-generation85 checkpoint and bounded counts were repeated successfully afterward. Public Markdown was formatted and checked with repository Markdown options.
- All thirteen complete independent final review partitions passed with no verified introduced in-scope defect. Together they covered all module implementations, affected corpora, workspace integration, original adopted outcomes, and this R1–R4 ledger. Scoped Task03 is complete. These results refer to the source checkpoint on `prototype/bounded-post-reduction`, based on `94ed5516b`; the PR commit identifies the published checkpoint.
- Validation is local. Independent reviews are static/read-only, not independent test execution, binary attestation or hosted CI. Default generation is regression coverage, not certification of every opt-in case.

### R4 — Explicit later owners and retained anchors

The immutable [historical follow-up ledger](https://github.com/live1206/typespec/blob/674e6ca75851acab5e4289e4034878664b102264/packages/http-client-csharp/docs/pre-emission-task03-follow-up-ledger.md) remains the exact original anchor registry. Its [frozen POC source directory](https://github.com/microsoft/typespec/tree/13780675cfa0a472fd13514bc34e12a3ec4d5eae/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/test) preserves the original source expectations. Deferral does not turn an accepted shortening into an unsupported case or permit weakening its retention counterpart.

| Original ledger row                             | Owner and retained obligation                                                                                                                                                                                                  |
| ----------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 1: unobserved namespace calls                   | Task04: remaining creation/default/array/cast/generic operands. Only the adopted typeof pair and independent declaration prerequisite are restored here.                                                                       |
| 1 supplement: qualified contexts                | Task04: complete Create/Kind/Zero/Array/Cast/Catch fixture, not an extracted Kind member.                                                                                                                                      |
| 2: reordered/multiple capture parameters        | Task04: parameter identity, explicit/omitted/named/reordered argument maps and every observed source.                                                                                                                          |
| 3: delegate contracts                           | Task04: actual Invoke contract, original `PlainDelegate callback = Target`, not implementation attributes.                                                                                                                     |
| 4: combined partial attributes                  | Task04: both attribute placements and original source-part relationships.                                                                                                                                                      |
| 5a: extension/this receiver capture             | Task07: exact receiver capture/override positives and retention. Ordinary static qualification remains Task06.                                                                                                                 |
| 5b: conditional reduced-extension capture       | Task13: exact `StructuralConditionalStaticReceiverReducedExtensionReceiverCapture(false/true)` assignment already agreed by the user; no general conditional-property expansion.                                               |
| 6: constructor/initializer capture              | Task04: selected construction/initializer type spelling and original text variants; required parentheses belong to Task05.                                                                                                     |
| 7a: enclosing lambda observation                | Task04: full original private-instance Capture/lambda scope and explicit/omitted text variants; current narrow retention tests do not complete its released positives.                                                         |
| 7b: this receiver inside outer capture          | Task07: both original nested-lambda variants and independent unobserved positives.                                                                                                                                             |
| 8: implicit collection capture                  | Task13: original conditional foreach/async/nested/shared/outer-capture cases. Ordinary static qualifiers remain Task06.                                                                                                        |
| 9: using/resource/disposal capture              | Task13: exact conditional resource/body coverage; ordinary static qualifiers Task06, grammar Task05.                                                                                                                           |
| 10: handler sibling capture                     | Task06 direct forms, Task13 conditional forms: all conditional/nested combinations, exact sibling text and useful unobserved positive.                                                                                         |
| 11: multiline caller-line effects               | Task04 type deletion, Task05 grouping, Task06 static deletion, Task07 this deletion: preserve LF/CRLF and actual caller-line values.                                                                                           |
| 12: trivia, directives and visibility           | Tasks04/05/06/07 by edited role: original boundary-comment positives, identifiers, source ownership and diagnostics. Current guards remain mandatory now.                                                                      |
| 13a: configuration/branch correspondence        | Task11 correspondence; Task16 branch-local static invocation: original varying-binding/capture and disabled-source positive/retention controls.                                                                                |
| 13b: optional ancestor/statement refinement     | Task14 actual-ancestor namespace scope, Task15 affected-statement scope: original extern/import/collision/later-block variations; no wider scope-veto experiment.                                                              |
| 13b supplement: conditional grouping            | Task12: original conditional-parentheses positives and safety controls.                                                                                                                                                        |
| 13c: integration admission                      | Task19: default/custom/disabled and actual input/factory/rewriter safeguards. Current route controls are mandatory now.                                                                                                        |
| 14a: ordinary/captured construction siblings    | Task04: original same-method construction case; the restored shared-looking typeof cases do not replace it.                                                                                                                    |
| 14b: concurrent/shared/later-unproven ownership | Task19 exhaustive integration; current per-occurrence independence remains mandatory and is tested in both orders.                                                                                                             |
| 15: adopted lifetime/fallback integration       | Task19: original mutation-restoration/physical-input/fallback/callback-once anchors. Their pre-emission mechanism is not recreated; the new route requires exact current-tree/model identity and immutable snapshot decisions. |

## Boundaries for this draft

Reference nullable `?` is preserved with its actual annotated declaration contract. Native Roslyn 4.8 Simplifier can drop it under the workspace's disabled nullable context, so exact native-output parity is not claimed for that documented case. Value-nullable/native parity and explicit reference contract/diagnostic regressions remain separate.

No all-19-task completion, broad SDK adoption, default activation, performance improvement, hosted-CI success or complete legacy removal is claimed. Further Task04 work follows Task03 completion and creation of the draft PR, with subsequent validated checkpoints pushed to that PR.
