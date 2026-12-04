// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Shared array and nullable wrapper type-name reduction helpers for declarations,
/// member signatures, and local variable declarations.
/// </summary>
internal static class ConstructedTypeNameReduction
{
    internal static ArrayTypeSyntax? TryShortenArray(ArrayTypeSyntax array, INamespaceSymbol ownerNamespace,
        SemanticModel model, QualifiedTypeNameReduction names) =>
        TryShortenArrayCore(array, ownerNamespace, model, names, null);

    internal static ArrayTypeSyntax? TryShortenLocalArray(ArrayTypeSyntax array, IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names) =>
        TryShortenArrayCore(array, ownerNamespace, model, names, declaredTypes);

    internal static NullableTypeSyntax? TryShortenNullable(NullableTypeSyntax nullable, IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names) =>
        TryShortenNullableCore(nullable, declaredTypes, ownerNamespace, model, names, false);

    internal static NullableTypeSyntax? TryShortenLocalNullable(NullableTypeSyntax nullable, IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names) =>
        TryShortenNullableCore(nullable, declaredTypes, ownerNamespace, model, names, true);

    internal static TypeSyntax? TryShortenSignatureWrapper(TypeSyntax type, ITypeSymbol declaredType,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names) => type switch
    {
        ArrayTypeSyntax array => TryShortenArray(array, ownerNamespace, model, names),
        NullableTypeSyntax nullable => TryShortenNullable(nullable, [declaredType], ownerNamespace, model, names),
        _ => null
    };

    internal static bool AreLocalWrapperTypesEquivalent(TypeSyntax original, TypeSyntax candidate, ITypeSymbol actualSyntaxType,
        IReadOnlyList<ITypeSymbol> declaredTypes, SemanticModel model)
    {
        if (declaredTypes.Count == 0)
        {
            return false;
        }
        var originalSpelling = SyntaxFactory.ParseTypeName(original.WithoutTrivia().ToFullString());
        var reference = model.GetSpeculativeTypeInfo(original.SpanStart, originalSpelling,
            SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        var replacement = model.GetSpeculativeTypeInfo(original.SpanStart, candidate,
            SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        if (reference == null || replacement == null ||
            !SymbolEqualityComparer.IncludeNullability.Equals(reference, replacement))
        {
            return false;
        }
        // Roslyn 4.8 adds a top-level annotation to flow-enabled local type queries,
        // but omits it from type-only speculative queries. Ignore ONLY that top level
        // when relating actual contracts to the original spelling. Nested annotations
        // and both complete speculative types still require IncludeNullability equality.
        var referenceWithoutTop = reference.WithNullableAnnotation(NullableAnnotation.None);
        return SymbolEqualityComparer.IncludeNullability.Equals(
                actualSyntaxType.WithNullableAnnotation(NullableAnnotation.None), referenceWithoutTop) &&
            declaredTypes.All(t => SymbolEqualityComparer.IncludeNullability.Equals(
                t.WithNullableAnnotation(NullableAnnotation.None), referenceWithoutTop));
    }

    private static ArrayTypeSyntax? TryShortenArrayCore(ArrayTypeSyntax array, INamespaceSymbol ownerNamespace,
        SemanticModel model, QualifiedTypeNameReduction names, IReadOnlyList<ITypeSymbol>? localTypes)
    {
        if (array.RankSpecifiers.Count != 1 || array.ElementType is not NameSyntax || array.ContainsAnnotations ||
            array.DescendantTrivia().Any(t => array.Span.Contains(t.Span)) ||
            model.GetTypeInfo(array).Type is not IArrayTypeSymbol originalType ||
            originalType.ElementType is INamedTypeSymbol { IsRefLikeType: true } ||
            names.TryShorten(array.ElementType, ownerNamespace) is not { } element)
        {
            return null;
        }
        var candidate = array.WithElementType(element);
        if (localTypes != null)
        {
            return AreLocalWrapperTypesEquivalent(array, candidate, originalType, localTypes, model) ? candidate : null;
        }
        var bound = model.GetSpeculativeTypeInfo(array.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace);
        return SymbolEqualityComparer.IncludeNullability.Equals(originalType, bound.Type) ? candidate : null;
    }

    private static NullableTypeSyntax? TryShortenNullableCore(NullableTypeSyntax nullable, IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace, SemanticModel model, QualifiedTypeNameReduction names, bool localDeclaration)
    {
        if (nullable.ElementType is not NameSyntax || nullable.ContainsAnnotations ||
            nullable.DescendantTrivia().Any(t => nullable.Span.Contains(t.Span)) ||
            model.GetTypeInfo(nullable).Type is not { } originalType ||
            model.GetTypeInfo(nullable.ElementType).Type is not INamedTypeSymbol leaf ||
            !IsSupportedNullableShape(originalType, leaf) || declaredTypes.Count == 0 ||
            declaredTypes.Any(t => t.NullableAnnotation != NullableAnnotation.Annotated ||
                !SymbolEqualityComparer.Default.Equals(t, originalType)) ||
            names.TryShorten(nullable.ElementType, ownerNamespace) is not { } element)
        {
            return null;
        }
        var candidate = nullable.WithElementType(element);
        if (localDeclaration)
        {
            return AreLocalWrapperTypesEquivalent(nullable, candidate, originalType, declaredTypes, model) ? candidate : null;
        }
        var bound = model.GetSpeculativeTypeInfo(nullable.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace);
        return SymbolEqualityComparer.IncludeNullability.Equals(originalType, bound.Type) ? candidate : null;
    }

    private static bool IsSupportedNullableShape(ITypeSymbol originalType, INamedTypeSymbol leaf)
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

    /// <summary>
    /// Shortens the leaf qualified type name inside composed array/nullable wrappers
    /// (e.g. <c>Box&lt;T&gt;?</c>, <c>Box&lt;T&gt;[]</c>, <c>T[][]</c>, <c>T?[]</c>, <c>T[]?</c>)
    /// in declarations and signatures, recording the leaf edit so <c>ApplyEdit</c> preserves
    /// inner generic type-argument reductions.
    /// </summary>
    internal static bool TryCollectWrappedTypeEdit(
        TypeSyntax wrapper,
        IReadOnlyList<ITypeSymbol> declaredTypes,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (wrapper is not (ArrayTypeSyntax or NullableTypeSyntax) ||
            wrapper.ContainsAnnotations ||
            declaredTypes.Count == 0)
        {
            return false;
        }

        // Unwrap nested ArrayTypeSyntax / NullableTypeSyntax layers to the leaf NameSyntax.
        TypeSyntax current = wrapper;
        while (current is ArrayTypeSyntax or NullableTypeSyntax)
        {
            if (current.ContainsAnnotations)
            {
                return false;
            }
            current = current switch
            {
                ArrayTypeSyntax array => array.ElementType,
                NullableTypeSyntax nullable => nullable.ElementType,
                _ => current
            };
        }

        if (current is not NameSyntax leaf || edits.ContainsKey(leaf) || leaf.ContainsAnnotations ||
            !SyntaxNodeBuckets.HasGlobalRoot(leaf))
        {
            return false;
        }

        var originalWrapperType = model.GetTypeInfo(wrapper).Type;
        var leafType = model.GetTypeInfo(leaf).Type as INamedTypeSymbol;
        if (originalWrapperType is null || leafType is null ||
            leafType.TypeKind == TypeKind.Error || leafType.IsRefLikeType || leafType.IsStatic || leafType.IsUnboundGenericType ||
            !IsValidWrappedSymbol(originalWrapperType))
        {
            return false;
        }

        foreach (var declared in declaredTypes)
        {
            if (!SymbolEqualityComparer.Default.Equals(declared, originalWrapperType))
            {
                return false;
            }
        }

        var shortenedLeaf = leafType.Arity == 0
            ? names.TryShorten(leaf, ownerNamespace)
            : generics.TryShortenTypeReference(leaf, leafType, ownerNamespace);
        if (shortenedLeaf is null)
        {
            return false;
        }

        var candidateWrapper = wrapper.ReplaceNode(leaf, shortenedLeaf);
        var specOriginal = model.GetSpeculativeTypeInfo(
            wrapper.SpanStart, SyntaxFactory.ParseTypeName(wrapper.ToString()), SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        var specCandidate = model.GetSpeculativeTypeInfo(
            wrapper.SpanStart, candidateWrapper, SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        if (specOriginal is null || specCandidate is null ||
            !SymbolEqualityComparer.Default.Equals(originalWrapperType, specOriginal) ||
            !SymbolEqualityComparer.IncludeNullability.Equals(specOriginal, specCandidate))
        {
            return false;
        }

        edits.Add(leaf, shortenedLeaf);
        return true;
    }

    private static bool IsValidWrappedSymbol(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => IsValidWrappedSymbol(array.ElementType),
        INamedTypeSymbol named when named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T && named.TypeArguments.Length == 1 =>
            named.TypeArguments[0].IsValueType &&
            named.TypeArguments[0].OriginalDefinition.SpecialType != SpecialType.System_Nullable_T &&
            IsValidWrappedSymbol(named.TypeArguments[0]),
        INamedTypeSymbol named => GenericTypeNameReduction.ValidType(named),
        _ => false
    };
}
