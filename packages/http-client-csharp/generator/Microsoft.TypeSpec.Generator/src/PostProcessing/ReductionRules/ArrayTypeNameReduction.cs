// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Proves an element-name edit while preserving the complete array wrapper.</summary>
internal static class ArrayTypeNameReduction
{
    internal static ArrayTypeSyntax? TryShorten(ArrayTypeSyntax array, INamespaceSymbol ownerNamespace,
        SemanticModel model, QualifiedTypeNameReduction names)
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
        var bound = model.GetSpeculativeTypeInfo(array.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace);
        return SymbolEqualityComparer.IncludeNullability.Equals(originalType, bound.Type) ? candidate : null;
    }
}
