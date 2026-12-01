// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct array/nullable return and parameter slots of ordinary member methods.</summary>
internal static class MethodSignatureConstructedTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Parent is not TypeDeclarationSyntax || method.ExplicitInterfaceSpecifier != null ||
                model.GetDeclaredSymbol(method) is not IMethodSymbol symbol)
            {
                continue;
            }
            var ownerNamespace = symbol.ContainingType.ContainingNamespace;
            Add(method.ReturnType, symbol.ReturnType, ownerNamespace, model, names, edits);
            foreach (var parameter in method.ParameterList.Parameters)
            {
                if (parameter.Type is { } type && model.GetDeclaredSymbol(parameter) is IParameterSymbol declared)
                {
                    Add(type, declared.Type, ownerNamespace, model, names, edits);
                }
            }
        }
    }

    private static void Add(TypeSyntax type, ITypeSymbol declaredType, INamespaceSymbol ownerNamespace,
        SemanticModel model, QualifiedTypeNameReduction names, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        TypeSyntax? shortened = type switch
        {
            // Newly admitted method slots retain illegal ref-like arrays. The existing
            // field/property array policy is deliberately not changed by this selector.
            ArrayTypeSyntax array when declaredType is IArrayTypeSymbol
                { ElementType: INamedTypeSymbol { IsRefLikeType: false } } =>
                ArrayTypeNameReduction.TryShorten(array, ownerNamespace, model, names),
            NullableTypeSyntax nullable => NullableTypeNameReduction.TryShorten(nullable, [declaredType], ownerNamespace, model, names),
            _ => null
        };
        if (shortened != null)
        {
            edits.Add(type, shortened);
        }
    }
}
