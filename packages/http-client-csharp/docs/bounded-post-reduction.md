<!-- cspell:ignore cref -->

# Bounded Post-Writing Reduction

Bounded post-writing reduction is a prepass in `GeneratedCodeWorkspace` that shortens `global::`-qualified type names using targeted, speculatively verified syntax rules before Roslyn's general `Simplifier.ReduceAsync`.

## Execution Pipeline

When `disable-roslyn-reduce` is false and no custom rewriters (`CodeModelGenerator.Instance.Rewriters.Count == 0`) are registered, `GeneratedCodeWorkspace.GetGeneratedFilesAsync` runs a two-stage hybrid pipeline:

1. **Bounded prepass (parallel per document):** Runs `MemberRemoverRewriter` followed by `BoundedPostReducer.Reduce(root, model)` across all generated documents in parallel.
2. **Single-solution Roslyn fallback (with per-document skip):** Commits prepass-only syntax edits (which never add or remove declarations) into one shared Roslyn `Solution`/`Project` snapshot and runs `Simplifier.ReduceAsync` only on documents where `BoundedPostReducer.NeedsRoslynSimplification` detects remaining reducible syntax, skipping Roslyn completely for already-clean documents. Any document modified by `MemberRemoverRewriter` is kept on an isolated per-document fork for fallback so removing an empty namespace in one file does not alter the compilation seen when simplifying sibling documents.

If `disable-roslyn-reduce` is enabled or any custom rewriter is registered, `GeneratedCodeWorkspace` bypasses the prepass and follows the standard per-document path.

## Architecture

Source lives under `packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/PostProcessing/BoundedPostReduction/`:

- **`BoundedPostReducer.cs`**: Entry point and single-batch `ReplaceNodes` coordinator. When both an outer generic type name and an inner generic type argument are edited in the same pass, `ApplyEdit` preserves the rewritten inner arguments.
- **`Infrastructure/`**:
  - `SyntaxNodeBuckets.cs`: Single-pass syntax collector that partitions candidate nodes for all rules, plus shared `HasGlobalRoot` and `EscapeIdentifier` helpers.
  - `ExistingNamespaceImportSafety.cs`: Proves lexical normal-import safety and caches compilation-wide import/alias environment facts. Supports a diagnostic-free fast path when `CS8019` is at its default `Hidden` severity and no unsupported directives or local aliases exist.
  - `QualifiedTypeNameReduction.cs`: Speculatively verified scalar type-name shortening.
  - `GenericTypeNameReduction.cs`: Speculatively verified constructed-generic outer name shortening that preserves original type-argument syntax and nullability contracts.
  - `ConstructedTypeNameReduction.cs`: Array and nullable wrapper reduction helpers, including Roslyn 4.8 flow-context local wrapper equivalence.
  - `SourceObservationSafety.cs`: Detects expression contexts where exact source spelling may be observed at runtime (`nameof`, `[CallerArgumentExpression]`, `[InterpolatedStringHandlerArgument]`, `Expression<TDelegate>` trees, custom interpolated string handlers).
- **`Rules/`**: Modular rule implementations grouped by syntax family.

## Global Safety Invariants

Every rule enforces the following before emitting an edit:

1. **Same-tree semantic model**: `BoundedPostReducer.Reduce` rejects mismatched syntax/model trees.
2. **Clean regular DLL compilation**: Documents with syntax diagnostics, non-regular `SourceCodeKind`, or non-DLL `OutputKind` are skipped.
3. **Directive allowlist**: Only `#nullable disable`, non-`CS8019` `#pragma warning`, and conditional directives (`#if`/`#elif`/`#else`/`#endif`) are allowed; any other directive skips the document so Roslyn fallback handles it.
4. **No new imports & no alias conflicts**: Rules never add `using` directives, never change `CS8019` reporting policy, and skip candidates whose shortened identifier collides with any in-scope `using` alias or `extern alias`.
5. **Speculative binding equivalence**: Every candidate edit is verified against `SemanticModel` speculative binding (`GetSpeculativeTypeInfo`, `GetSpeculativeSymbolInfo`, or `TryGetSpeculativeSemanticModel`) before being added to the edit batch.
6. **Trivia & annotation preservation**: Nodes with opaque syntax annotations or interior trivia are retained unchanged.

## Supported Rules

| Rule                                | Scope                                                                                                                                    | Key Guards                                                                                                                                                                                                      |
| ----------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `DeclarationTypeReductionRule`      | Field and property declarations (scalar, array, nullable, constructed generic outer).                                                    | Skips explicit interface properties, jagged arrays, `ref struct` array/nullable errors, and generic constraint errors.                                                                                          |
| `MethodSignatureReductionRule`      | Method return and parameter types (scalar, array, nullable, constructed generic outer).                                                  | Skips explicit interface implementations; isolates invalid generic constraint slots.                                                                                                                            |
| `ConstructorSignatureReductionRule` | Constructor parameter types (scalar, array, nullable).                                                                                   | Speculative wrapper & scalar binding equivalence.                                                                                                                                                               |
| `DelegateSignatureReductionRule`    | Delegate return and parameter types (scalar, array, nullable).                                                                           | Speculative wrapper & scalar binding equivalence.                                                                                                                                                               |
| `EventTypeReductionRule`            | Event-field and explicit `add`/`remove` event types (scalar and nullable delegate).                                                      | Requires `TypeKind.Delegate`; skips explicit interface events.                                                                                                                                                  |
| `OperatorSignatureReductionRule`    | Unary/binary operator and implicit/explicit conversion signature types.                                                                  | Skips explicit interface operators.                                                                                                                                                                             |
| `LocalDeclarationReductionRule`     | Local variable declarations in ordinary member methods (scalar, array, nullable).                                                        | Excludes `using`/`await`/modifier locals, lambdas, and local functions; preserves flow-context nullability equivalence.                                                                                         |
| `InheritanceTypeReductionRule`      | Type base lists and generic `where T : ...` type constraints on types/methods/delegates.                                                 | Speculative binding equivalence.                                                                                                                                                                                |
| `ReturnTypeOfBodyReductionRule`     | Two-statement `T seed = default; return PrivateHelper(typeof(T));` member method bodies.                                                 | Retains `typeof(...)` operand when the helper can observe argument source text.                                                                                                                                 |
| `StaticMemberReceiverReductionRule` | `global::Ns.Type.Member` static method, field, property, and enum receivers.                                                             | Verifies receiver, member, and invocation overload binding; excludes source-observed contexts.                                                                                                                  |
| `ObjectCreationTypeReductionRule`   | `new global::Ns.Type(...)` and `new global::Ns.Box<T>(...)` expressions.                                                                 | Verifies constructor overload binding; excludes source-observed contexts.                                                                                                                                       |
| `CastAndPatternTypeReductionRule`   | Scalar and generic cast, `as`, `is`, and type/declaration pattern types in bounded statement, expression-body, and initializer contexts. | Uses O(1) expression speculation fast paths for casts/`as`/`is`, reparses and speculatively binds patterns/ambiguous casts, composes outer generic edits via `ApplyEdit`, and retains source-observed contexts. |
| `GenericTypeArgumentReductionRule`  | `global::`-rooted scalar and generic type arguments inside `TypeArgumentListSyntax`.                                                     | Excludes source-observed contexts; composes with outer generic edits via `ApplyEdit`.                                                                                                                           |
| `XmlCrefTypeReductionRule`          | XML documentation `cref` type and `Type.Member` references.                                                                              | Uses `TryGetSpeculativeSemanticModel` for cref binding verification.                                                                                                                                            |

## Residual Constructs Left to Roslyn Fallback

Constructs intentionally outside the bounded rule set—such as explicit interface implementations, nested type qualifications, generic static receivers, unsupported cast/pattern forms, attribute expressions, redundant parentheses, and `this.` qualifications—are left unchanged by the prepass and simplified by `Simplifier.ReduceAsync`.

## Known Inherited Limitations (Native Roslyn Parity)

The hybrid pipeline targets byte-identical parity with native `Simplifier.ReduceAsync` on the active compilation:

- **Conditional compilation (`#if`):** Like native Roslyn `Simplifier.ReduceAsync`, both the prepass and fallback bind only the active preprocessor configuration; symbols declared solely inside inactive `#if` branches are not analyzed across alternate symbol definitions.
- **Implicit collection-initializer `Add` source observation:** Like native Roslyn `Simplifier.ReduceAsync`, `SourceObservationSafety` inspects explicit `ArgumentSyntax` nodes and does not detect `[CallerArgumentExpression]` on implicit collection-initializer `Add(...)` calls (e.g., `new Bag { new global::N.Item() }`).
