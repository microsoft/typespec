// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects ordinary event types; event bodies and subscription expressions are untouched.</summary>
internal static class EventTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var declaration in root.DescendantNodes().OfType<EventFieldDeclarationSyntax>())
        {
            if (declaration.Parent is TypeDeclarationSyntax &&
                model.GetDeclaredSymbol(declaration.Declaration.Variables[0]) is IEventSymbol { Type.TypeKind: TypeKind.Delegate } owner &&
                names.TryShorten(declaration.Declaration.Type, owner.ContainingType.ContainingNamespace) is { } shortened)
            {
                edits.Add(declaration.Declaration.Type, shortened);
            }
        }
        foreach (var declaration in root.DescendantNodes().OfType<EventDeclarationSyntax>())
        {
            if (declaration.Parent is TypeDeclarationSyntax && declaration.ExplicitInterfaceSpecifier == null &&
                model.GetDeclaredSymbol(declaration) is IEventSymbol { Type.TypeKind: TypeKind.Delegate } owner &&
                names.TryShorten(declaration.Type, owner.ContainingType.ContainingNamespace) is { } shortened)
            {
                edits.Add(declaration.Type, shortened);
            }
        }
    }
}
