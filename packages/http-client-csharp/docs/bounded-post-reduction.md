<!-- cspell:ignore cref -->

# Bounded Post-Writing Reduction

Bounded post-writing reduction is an opt-in prepass in `GeneratedCodeWorkspace` that shortens `global::`-qualified type names using targeted, speculatively verified syntax rules before (or instead of) Roslyn's general `Simplifier.ReduceAsync`.

## Activation Modes

Default behavior is unchanged: generated documents run through `Simplifier.ReduceAsync` unless opted in via environment variables read when `GeneratedCodeWorkspace` is constructed.

| Mode                     | Environment Variables                                                                      | Behavior                                                                                                                                                                                                                                                         |
| ------------------------ | ------------------------------------------------------------------------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Default**              | _(none)_                                                                                   | Standard Roslyn `Simplifier.ReduceAsync`.                                                                                                                                                                                                                        |
| **Bounded-only**         | `TYPESPEC_BOUNDED_POST_REDUCTION=true`                                                     | Runs `BoundedPostReducer.Reduce(..., allowUnusedNormalImports: false)` with no Roslyn fallback. Unsupported constructs keep their original spelling.                                                                                                             |
| **Hybrid (recommended)** | `TYPESPEC_BOUNDED_POST_REDUCTION=true` and `TYPESPEC_BOUNDED_POST_REDUCTION_FALLBACK=true` | Runs `BoundedPostReducer.Reduce(..., allowUnusedNormalImports: true)` across all generated documents in parallel, commits all prepass edits into a single shared Roslyn `Solution`/`Project` snapshot, and runs `Simplifier.ReduceAsync` on the residual syntax. |

If `disable-roslyn-reduce` is enabled or any custom rewriter (`CodeModelGenerator.Instance.Rewriters.Count > 0`) is registered, `GeneratedCodeWorkspace` bypasses bounded reduction and follows the standard path.

## Architecture

Source lives under `packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/PostProcessing/BoundedPostReduction/`:

- **`BoundedPostReducer.cs`**: Entry point and single-batch `ReplaceNodes` coordinator. When both an outer generic type name and an inner generic type argument are edited in the same pass, `ApplyEdit` preserves the rewritten inner arguments.
- **`Infrastructure/`**:
  - `SyntaxNodeBuckets.cs`: Single-pass syntax collector that partitions candidate nodes for all rules, plus shared `HasGlobalRoot` and `EscapeIdentifier` helpers.
  - `ExistingNamespaceImportSafety.cs`: Proves lexical normal-import safety and caches compilation-wide import/alias environment facts. Supports a diagnostic-free fast path when `CS8019` is at its default `Hidden` severity and no unsupported directives or blocking aliases exist.
  - `QualifiedTypeNameReduction.cs`: Speculatively verified scalar type-name shortening.
  - `GenericTypeNameReduction.cs`: Speculatively verified constructed-generic outer name shortening that preserves original type-argument syntax and nullability contracts.
  - `ConstructedTypeNameReduction.cs`: Array and nullable wrapper reduction helpers, including Roslyn 4.8 flow-context local wrapper equivalence.
  - `SourceObservationSafety.cs`: Detects expression contexts where exact source spelling may be observed at runtime (`nameof`, `[CallerArgumentExpression]`, `[InterpolatedStringHandlerArgument]`, `Expression<TDelegate>` trees, custom interpolated string handlers).
- **`Rules/`**: Modular rule implementations grouped by syntax family.

## Global Safety Invariants

Every rule enforces the following before emitting an edit:

1. **Same-tree semantic model**: `BoundedPostReducer.Reduce` rejects mismatched syntax/model trees.
2. **Clean regular DLL compilation**: Documents with syntax diagnostics, non-regular `SourceCodeKind`, or non-DLL `OutputKind` are skipped.
3. **Directive allowlist**: Only `#nullable disable` and non-`CS8019` `#pragma warning` directives are allowed in bounded-only mode; conditional directives (`#if`/`#elif`/`#else`/`#endif`) are additionally permitted in hybrid mode. Any other directive skips the document.
4. **No new imports & no alias conflicts**: Rules never add `using` directives, never change `CS8019` reporting policy, and skip candidates whose shortened identifier collides with any in-scope `using` alias or `extern alias`.
5. **Speculative binding equivalence**: Every candidate edit is verified against `SemanticModel` speculative binding (`GetSpeculativeTypeInfo`, `GetSpeculativeSymbolInfo`, or `TryGetSpeculativeSemanticModel`) before being added to the edit batch.
6. **Trivia & annotation preservation**: Nodes with opaque syntax annotations or interior trivia are retained unchanged.

## Supported Rules

| Rule                                          | Scope                                                                                             | Key Guards                                                                                                              |
| --------------------------------------------- | ------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------- |
| `DeclarationTypeReductionRule`                | Field and property declarations (scalar, array, nullable, constructed generic outer names).       | Skips explicit interface properties, jagged arrays, `ref struct` array/nullable errors, and generic constraint errors.  |
| `MethodSignatureReductionRule`                | Method return and parameter types (scalar, array, nullable, constructed generic outer names).     | Skips explicit interface implementations; isolates invalid generic constraint slots.                                    |
| `ConstructorSignatureReductionRule`           | Constructor parameter types (scalar, array, nullable).                                            | Speculative wrapper & scalar binding equivalence.                                                                       |
| `DelegateSignatureReductionRule`              | Delegate return and parameter types (scalar, array, nullable).                                    | Speculative wrapper & scalar binding equivalence.                                                                       |
| `EventTypeReductionRule`                      | Event-field and explicit `add`/`remove` event types (scalar and nullable delegate).               | Requires `TypeKind.Delegate`; skips explicit interface events.                                                          |
| `OperatorSignatureReductionRule`              | Unary/binary operator and implicit/explicit conversion signature types (scalar, array, nullable). | Skips explicit interface operators.                                                                                     |
| `LocalDeclarationReductionRule`               | Local variable declarations in ordinary member methods (scalar, array, nullable).                 | Excludes `using`/`await`/modifier locals, lambdas, and local functions; preserves flow-context nullability equivalence. |
| `InheritanceTypeReductionRule`                | Type base lists and generic `where T : ...` type constraints on types, methods, and delegates.    | Speculative binding equivalence.                                                                                        |
| `ReturnTypeOfBodyReductionRule`               | Two-statement `T seed = default; return PrivateHelper(typeof(T));` member method bodies.          | Retains `typeof(...)` operand when the helper can observe argument source text.                                         |
| `StaticMemberReceiverReductionRule`           | `global::Ns.Type.Member` static method, field, property, and enum receivers.                      | Verifies receiver, member, and invocation overload binding; excludes source-observed contexts.                          |
| `ObjectCreationTypeReductionRule` _(hybrid)_  | `new global::Ns.Type(...)` and `new global::Ns.Box<T>(...)` expressions.                          | Verifies constructor overload binding; excludes source-observed contexts.                                               |
| `GenericTypeArgumentReductionRule` _(hybrid)_ | `global::`-rooted scalar and generic type arguments inside `TypeArgumentListSyntax`.              | Excludes source-observed contexts; composes with outer generic edits via `ApplyEdit`.                                   |
| `XmlCrefTypeReductionRule` _(hybrid)_         | XML documentation `cref` type and `Type.Member` references.                                       | Uses `TryGetSpeculativeSemanticModel` for cref binding verification.                                                    |

## Residual Constructs Left to Roslyn Fallback

In hybrid mode, constructs intentionally outside the bounded rule set—such as explicit interface implementations, nested type qualifications, generic static receivers, cast/pattern/attribute expressions, redundant parentheses, and `this.` qualifications—are left unchanged by the prepass and simplified by `Simplifier.ReduceAsync`.
