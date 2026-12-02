// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Preserves a nullable wrapper and its actual declared annotation while proving the named leaf.</summary>
internal static class NullableTypeNameReduction
{
    internal static NullableTypeSyntax? TryShorten(NullableTypeSyntax nullable, IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names) =>
        TryShortenCore(nullable, declaredTypes, ownerNamespace, model, names, false);

    internal static NullableTypeSyntax? TryShortenLocal(NullableTypeSyntax nullable, IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names) =>
        TryShortenCore(nullable, declaredTypes, ownerNamespace, model, names, true);

    private static NullableTypeSyntax? TryShortenCore(NullableTypeSyntax nullable, IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names, bool localDeclaration)
    {
        if (nullable.ElementType is not NameSyntax || nullable.ContainsAnnotations ||
            nullable.DescendantTrivia().Any(t => nullable.Span.Contains(t.Span)) ||
            model.GetTypeInfo(nullable).Type is not { } originalType ||
            model.GetTypeInfo(nullable.ElementType).Type is not INamedTypeSymbol leaf ||
            !IsSupportedShape(originalType, leaf) || declaredTypes.Count == 0 ||
            declaredTypes.Any(t => t.NullableAnnotation != NullableAnnotation.Annotated ||
                !SymbolEqualityComparer.Default.Equals(t, originalType)) ||
            names.TryShorten(nullable.ElementType, ownerNamespace) is not { } element)
        {
            return null;
        }
        var candidate = nullable.WithElementType(element);
        if (localDeclaration)
        {
            return LocalWrapperTypeBinding.AreEquivalent(nullable, candidate, originalType, declaredTypes, model) ? candidate : null;
        }
        var bound = model.GetSpeculativeTypeInfo(nullable.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace);
        // Roslyn 4.8 type-syntax queries omit the top-level annotation. The original
        // declaration contracts are checked separately; retain their literal '?' and context.
        return SymbolEqualityComparer.IncludeNullability.Equals(originalType, bound.Type) ? candidate : null;
    }

    private static bool IsSupportedShape(ITypeSymbol originalType, INamedTypeSymbol leaf)
    {
        if (leaf.TypeKind == TypeKind.Error || leaf.IsRefLikeType)
        {
            return false;
        }
        if (originalType.IsReferenceType)
        {
            return SymbolEqualityComparer.Default.Equals(originalType, leaf);
        }
        return leaf.IsValueType && originalType is INamedTypeSymbol named &&
            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            named.TypeArguments.Length == 1 && SymbolEqualityComparer.Default.Equals(named.TypeArguments[0], leaf);
    }
}
