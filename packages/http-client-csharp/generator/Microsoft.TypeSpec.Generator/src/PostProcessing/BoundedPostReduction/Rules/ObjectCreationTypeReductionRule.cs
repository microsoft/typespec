// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Shortens qualified scalar and constructed-generic object-creation type names
/// (e.g. <c>new global::Ns.Type(...)</c> to <c>new Type(...)</c>) while preserving
/// constructors, generic argument syntax, and source-observed text.
/// </summary>
internal static class ObjectCreationTypeReductionRule
{
    internal static void CollectEdits(
        IReadOnlyList<ObjectCreationExpressionSyntax> creations,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        bool allowUnusedNormalImports,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var creation in creations)
        {
            var original = creation.Type;
            if (edits.ContainsKey(original) || original.ContainsAnnotations || !SyntaxNodeBuckets.HasGlobalRoot(original))
            {
                continue;
            }

            if (creation.Ancestors().Any(a => a is AttributeSyntax or CrefSyntax) ||
                SourceObservationSafety.IsSourceObserved(creation, model))
            {
                continue;
            }

            if (model.GetOperation(creation) is not IObjectCreationOperation origOp ||
                origOp.Constructor is null ||
                origOp.Type is not INamedTypeSymbol origType)
            {
                continue;
            }

            var typeSymbolInfo = model.GetSymbolInfo(original);
            if (typeSymbolInfo.CandidateReason != CandidateReason.None ||
                typeSymbolInfo.Symbol is not INamedTypeSymbol target ||
                target.TypeKind == TypeKind.Error || target.ContainingType != null || target.IsUnboundGenericType ||
                !SymbolEqualityComparer.Default.Equals(target, origType))
            {
                continue;
            }

            TypeSyntax? candidateType;
            if (target.Arity == 0)
            {
                var isSimple = original is QualifiedNameSyntax { Right: IdentifierNameSyntax } or
                    AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
                if (!isSimple || original.DescendantTrivia().Any(t => original.Span.Contains(t.Span)))
                {
                    continue;
                }

                candidateType = SyntaxFactory.ParseName(SyntaxNodeBuckets.EscapeIdentifier(target.Name))
                    .WithTriviaFrom(original);
            }
            else
            {
                var terminal = original switch
                {
                    QualifiedNameSyntax { Right: GenericNameSyntax generic } => generic,
                    AliasQualifiedNameSyntax { Name: GenericNameSyntax generic } => generic,
                    _ => null
                };
                if (terminal is null || !GenericTypeNameReduction.ValidType(target) ||
                    original.DescendantTrivia().Any(t => original.Span.Contains(t.Span) &&
                        !(terminal.TypeArgumentList.FullSpan.Contains(t.Span) &&
                            (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))) ||
                    GenericTypeNameReduction.HasErrorConstraint(target) && model.GetDiagnostics(creation.Span).Any(d => d.Severity == DiagnosticSeverity.Error))
                {
                    continue;
                }

                candidateType = terminal.WithTriviaFrom(original);
            }

            if (imports.HasAliasConflict(original, target.Name))
            {
                continue;
            }

            var ownerNamespace = model.GetEnclosingSymbol(creation.SpanStart)?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            if (!SymbolEqualityComparer.Default.Equals(
                model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
                model.Compilation.GetCompilationNamespace(ownerNamespace)))
            {
                var allowed = allowUnusedNormalImports
                    ? imports.HasUsedOrActivatableImport(original, target.ContainingNamespace)
                    : imports.HasUsedImport(original, target.ContainingNamespace);
                if (!allowed)
                {
                    continue;
                }
            }

            var candidateCreation = creation.WithType(candidateType);
            var specInfo = model.GetSpeculativeSymbolInfo(
                creation.SpanStart, candidateCreation, SpeculativeBindingOption.BindAsExpression);
            if (specInfo.CandidateReason != CandidateReason.None ||
                specInfo.Symbol is not IMethodSymbol specCtor ||
                !SymbolEqualityComparer.IncludeNullability.Equals(origOp.Constructor, specCtor) ||
                !SymbolEqualityComparer.IncludeNullability.Equals(origOp.Constructor.ContainingType, specCtor.ContainingType))
            {
                continue;
            }

            edits.Add(original, candidateType);
        }
    }
}
