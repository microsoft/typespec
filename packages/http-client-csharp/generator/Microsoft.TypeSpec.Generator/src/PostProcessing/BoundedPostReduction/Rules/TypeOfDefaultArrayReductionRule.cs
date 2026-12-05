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
/// Shortens qualified scalar and constructed-generic type names inside
/// <c>typeof(T)</c>, <c>default(T)</c>, and array-creation expressions (<c>new T[...]</c>)
/// while preserving type binding, array rank/element semantics, and source-observed text.
/// </summary>
internal static class TypeOfDefaultArrayReductionRule
{
    internal static void CollectEdits(
        IReadOnlyList<TypeOfExpressionSyntax>? typeOfExpressions,
        IReadOnlyList<DefaultExpressionSyntax>? defaultExpressions,
        IReadOnlyList<ArrayCreationExpressionSyntax>? arrayCreations,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (typeOfExpressions is not null)
        {
            CollectTypeOfEdits(typeOfExpressions, model, imports, names, edits);
        }

        if (defaultExpressions is not null)
        {
            CollectDefaultEdits(defaultExpressions, model, imports, names, edits);
        }

        if (arrayCreations is not null)
        {
            CollectArrayCreationEdits(arrayCreations, model, imports, names, edits);
        }
    }

    private static void CollectTypeOfEdits(
        IReadOnlyList<TypeOfExpressionSyntax> typeOfExpressions,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var typeOf in typeOfExpressions)
        {
            var original = typeOf.Type;
            if (edits.ContainsKey(original) || original.ContainsAnnotations ||
                SourceObservationSafety.IsSourceObserved(typeOf, model))
            {
                continue;
            }

            if (model.GetOperation(typeOf) is not ITypeOfOperation origOp ||
                origOp.TypeOperand is not INamedTypeSymbol target ||
                target.TypeKind == TypeKind.Error || target.ContainingType != null || target.IsUnboundGenericType ||
                model.GetTypeInfo(original).Type is not INamedTypeSymbol syntaxTarget ||
                !SymbolEqualityComparer.Default.Equals(target, syntaxTarget))
            {
                continue;
            }

            var ownerNamespace = model.GetEnclosingSymbol(typeOf.SpanStart)?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            var candidate = TryShortenExpressionType(original, syntaxTarget, ownerNamespace, model, imports, names);
            if (candidate is null)
            {
                continue;
            }

            var specInfo = model.GetSpeculativeTypeInfo(
                typeOf.SpanStart, typeOf.WithType(candidate), SpeculativeBindingOption.BindAsExpression);
            if (!SymbolEqualityComparer.IncludeNullability.Equals(origOp.Type, specInfo.Type))
            {
                continue;
            }

            edits.Add(original, candidate);
        }
    }

    private static void CollectDefaultEdits(
        IReadOnlyList<DefaultExpressionSyntax> defaultExpressions,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var defaultExpr in defaultExpressions)
        {
            var original = defaultExpr.Type;
            if (edits.ContainsKey(original) || original.ContainsAnnotations ||
                SourceObservationSafety.IsSourceObserved(defaultExpr, model))
            {
                continue;
            }

            if (model.GetOperation(defaultExpr) is not IDefaultValueOperation origOp ||
                origOp.Type is not INamedTypeSymbol opType ||
                opType.TypeKind == TypeKind.Error || opType.ContainingType != null || opType.IsStatic || opType.IsUnboundGenericType ||
                model.GetTypeInfo(original).Type is not INamedTypeSymbol syntaxTarget ||
                !SymbolEqualityComparer.Default.Equals(opType, syntaxTarget))
            {
                continue;
            }

            var ownerNamespace = model.GetEnclosingSymbol(defaultExpr.SpanStart)?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            var candidate = TryShortenExpressionType(original, syntaxTarget, ownerNamespace, model, imports, names);
            if (candidate is null)
            {
                continue;
            }

            var specInfo = model.GetSpeculativeTypeInfo(
                defaultExpr.SpanStart, defaultExpr.WithType(candidate), SpeculativeBindingOption.BindAsExpression);
            if (!SymbolEqualityComparer.IncludeNullability.Equals(opType, specInfo.Type))
            {
                continue;
            }

            edits.Add(original, candidate);
        }
    }

    private static void CollectArrayCreationEdits(
        IReadOnlyList<ArrayCreationExpressionSyntax> arrayCreations,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var creation in arrayCreations)
        {
            var original = creation.Type.ElementType;
            if (edits.ContainsKey(original) || original.ContainsAnnotations ||
                SourceObservationSafety.IsSourceObserved(creation, model))
            {
                continue;
            }

            if (model.GetOperation(creation) is not IArrayCreationOperation origOp ||
                origOp.Type is not IArrayTypeSymbol origArrayType)
            {
                continue;
            }

            ITypeSymbol unwrapped = origArrayType;
            for (var i = 0; i < creation.Type.RankSpecifiers.Count; i++)
            {
                if (unwrapped is not IArrayTypeSymbol arrayLayer)
                {
                    unwrapped = null!;
                    break;
                }
                unwrapped = arrayLayer.ElementType;
            }

            if (unwrapped is not INamedTypeSymbol elementType ||
                elementType.TypeKind == TypeKind.Error || elementType.ContainingType != null || elementType.IsStatic || elementType.IsRefLikeType || elementType.IsUnboundGenericType ||
                model.GetTypeInfo(original).Type is not INamedTypeSymbol syntaxTarget ||
                !SymbolEqualityComparer.Default.Equals(elementType, syntaxTarget))
            {
                continue;
            }

            var ownerNamespace = model.GetEnclosingSymbol(creation.SpanStart)?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            var candidate = TryShortenExpressionType(original, syntaxTarget, ownerNamespace, model, imports, names);
            if (candidate is null)
            {
                continue;
            }

            var candidateCreation = creation.WithType(creation.Type.WithElementType(candidate));
            var specInfo = model.GetSpeculativeTypeInfo(
                creation.SpanStart, candidateCreation, SpeculativeBindingOption.BindAsExpression);
            if (specInfo.Type is not IArrayTypeSymbol specArrayType ||
                !SymbolEqualityComparer.IncludeNullability.Equals(origArrayType, specArrayType))
            {
                continue;
            }

            edits.Add(original, candidate);
        }
    }

    private static NameSyntax? TryShortenExpressionType(
        TypeSyntax original,
        INamedTypeSymbol target,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        QualifiedTypeNameReduction names)
    {
        if (target.Arity == 0)
        {
            return names.TryShorten(original, ownerNamespace);
        }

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
            GenericTypeNameReduction.HasErrorConstraint(target) &&
            model.GetDiagnostics(original.Span).Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        if (imports.HasAliasConflict(original, target.Name))
        {
            return null;
        }

        if (!SymbolEqualityComparer.Default.Equals(
            model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
            model.Compilation.GetCompilationNamespace(ownerNamespace)) &&
            !imports.HasUsedOrActivatableImport(original, target.ContainingNamespace))
        {
            return null;
        }

        var candidate = terminal.WithTriviaFrom(original);
        var originalBinding = model.GetSpeculativeTypeInfo(
            original.SpanStart, SyntaxFactory.ParseTypeName(original.ToString()), SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        var candidateBinding = model.GetSpeculativeTypeInfo(
            original.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        return originalBinding is not null &&
            SymbolEqualityComparer.IncludeNullability.Equals(target.WithNullableAnnotation(originalBinding.NullableAnnotation), originalBinding) &&
            SymbolEqualityComparer.IncludeNullability.Equals(originalBinding, candidateBinding)
            ? candidate
            : null;
    }
}
