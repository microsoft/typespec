// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Compares local type spellings without confusing flow-query top annotations with declaration contracts.</summary>
internal static class LocalWrapperTypeBinding
{
    internal static bool AreEquivalent(TypeSyntax original, TypeSyntax candidate, ITypeSymbol actualSyntaxType,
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
        // The caller preserves the literal wrapper and the original declaration context.
        var referenceWithoutTop = reference.WithNullableAnnotation(NullableAnnotation.None);
        return SymbolEqualityComparer.IncludeNullability.Equals(
                actualSyntaxType.WithNullableAnnotation(NullableAnnotation.None), referenceWithoutTop) &&
            declaredTypes.All(t => SymbolEqualityComparer.IncludeNullability.Equals(
                t.WithNullableAnnotation(NullableAnnotation.None), referenceWithoutTop));
    }
}
