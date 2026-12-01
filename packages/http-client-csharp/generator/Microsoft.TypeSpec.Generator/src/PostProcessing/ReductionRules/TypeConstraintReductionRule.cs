// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects type constraints on named types, named delegates, and ordinary member methods.</summary>
internal static class TypeConstraintReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var clause in root.DescendantNodes().OfType<TypeParameterConstraintClauseSyntax>())
        {
            ISymbol? owner = clause.Parent switch
            {
                TypeDeclarationSyntax declaration => model.GetDeclaredSymbol(declaration),
                DelegateDeclarationSyntax declaration => model.GetDeclaredSymbol(declaration),
                MethodDeclarationSyntax { Parent: TypeDeclarationSyntax, ExplicitInterfaceSpecifier: null } method => model.GetDeclaredSymbol(method),
                _ => null
            };
            if (owner == null)
            {
                continue;
            }
            foreach (var constraint in clause.Constraints.OfType<TypeConstraintSyntax>())
            {
                if (names.TryShorten(constraint.Type, owner.ContainingNamespace) is { } shortened)
                {
                    edits.Add(constraint.Type, shortened);
                }
            }
        }
    }
}
