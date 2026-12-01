// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Proves direct array/nullable signature wrappers against their actual declared slot type.</summary>
internal static class SignatureWrapperTypeNameReduction
{
    internal static TypeSyntax? TryShorten(TypeSyntax type, ITypeSymbol declaredType, INamespaceSymbol ownerNamespace,
        SemanticModel model, QualifiedTypeNameReduction names) => type switch
        {
            // Preserve the published signature guard in addition to the shared array proof.
            ArrayTypeSyntax array when declaredType is IArrayTypeSymbol
                { ElementType: INamedTypeSymbol { IsRefLikeType: false } } =>
                ArrayTypeNameReduction.TryShorten(array, ownerNamespace, model, names),
            NullableTypeSyntax nullable => NullableTypeNameReduction.TryShorten(nullable, [declaredType], ownerNamespace, model, names),
            _ => null
        };
}
