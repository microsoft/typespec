// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects simple class/interface base types, never primary-constructor base-call syntax.</summary>
internal static class BaseTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var baseType in root.DescendantNodes().OfType<SimpleBaseTypeSyntax>())
        {
            if (baseType.Parent is BaseListSyntax { Parent: TypeDeclarationSyntax declaration } &&
                model.GetDeclaredSymbol(declaration) is INamedTypeSymbol owner &&
                names.TryShorten(baseType.Type, owner.ContainingNamespace) is { } shortened)
            {
                edits.Add(baseType.Type, shortened);
            }
        }
    }
}
