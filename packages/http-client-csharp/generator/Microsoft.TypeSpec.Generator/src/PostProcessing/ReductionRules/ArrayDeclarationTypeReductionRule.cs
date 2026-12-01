// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Composes a proved element name into direct field/property arrays without changing array shape.</summary>
internal static class ArrayDeclarationTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var array in root.DescendantNodes().OfType<ArrayTypeSyntax>())
        {
            var ownerNamespace = GetOwnerNamespace(array, model);
            if (ownerNamespace != null &&
                ArrayTypeNameReduction.TryShorten(array, ownerNamespace, model, names) is { } candidate)
            {
                edits.Add(array, candidate);
            }
        }
    }

    private static INamespaceSymbol? GetOwnerNamespace(ArrayTypeSyntax array, SemanticModel model)
    {
        if (array.Parent is VariableDeclarationSyntax { Parent: FieldDeclarationSyntax } variables &&
            ReferenceEquals(variables.Type, array) &&
            model.GetDeclaredSymbol(variables.Variables[0]) is IFieldSymbol field)
        {
            return field.ContainingType.ContainingNamespace;
        }
        if (array.Parent is PropertyDeclarationSyntax { Parent: TypeDeclarationSyntax, ExplicitInterfaceSpecifier: null } property &&
            ReferenceEquals(property.Type, array) && model.GetDeclaredSymbol(property) is IPropertySymbol symbol)
        {
            return symbol.ContainingType.ContainingNamespace;
        }
        return null;
    }
}
