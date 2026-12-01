// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects ordinary member property types; accessors and initializers are untouched.</summary>
internal static class PropertyTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var property in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
        {
            if (property.Parent is TypeDeclarationSyntax && property.ExplicitInterfaceSpecifier == null &&
                model.GetDeclaredSymbol(property) is IPropertySymbol owner &&
                names.TryShorten(property.Type, owner.ContainingType.ContainingNamespace) is { } shortened)
            {
                edits.Add(property.Type, shortened);
            }
        }
    }
}
