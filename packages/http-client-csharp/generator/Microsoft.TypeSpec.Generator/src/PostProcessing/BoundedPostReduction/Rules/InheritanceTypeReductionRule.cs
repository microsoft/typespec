// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Reduces direct qualified base-list types and generic type constraint types.</summary>
internal static class InheritanceTypeReductionRule
{
    internal static void CollectEdits(
        List<SimpleBaseTypeSyntax>? baseTypes,
        List<TypeParameterConstraintClauseSyntax>? constraints,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (baseTypes is not null)
        {
            foreach (var baseType in baseTypes)
            {
                if (baseType.Parent is BaseListSyntax { Parent: BaseTypeDeclarationSyntax ownerDecl } &&
                    model.GetDeclaredSymbol(ownerDecl) is { } owner)
                {
                    if (names.TryShorten(baseType.Type, owner.ContainingNamespace) is { } shortened)
                    {
                        edits.Add(baseType.Type, shortened);
                    }
                    else if (model.GetTypeInfo(baseType.Type).Type is INamedTypeSymbol target &&
                        target.Arity > 0 &&
                        generics.TryShortenTypeReference(baseType.Type, target, owner.ContainingNamespace) is { } generic)
                    {
                        edits.Add(baseType.Type, generic);
                    }
                }
            }
        }

        if (constraints is not null)
        {
            foreach (var clause in constraints)
            {
                ISymbol? owner = clause.Parent switch
                {
                    TypeDeclarationSyntax typeDecl => model.GetDeclaredSymbol(typeDecl),
                    MethodDeclarationSyntax methodDecl => model.GetDeclaredSymbol(methodDecl),
                    DelegateDeclarationSyntax delegateDecl => model.GetDeclaredSymbol(delegateDecl),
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
                    else if (model.GetTypeInfo(constraint.Type).Type is INamedTypeSymbol target &&
                        target.Arity > 0 &&
                        generics.TryShortenTypeReference(constraint.Type, target, owner.ContainingNamespace) is { } generic)
                    {
                        edits.Add(constraint.Type, generic);
                    }
                }
            }
        }
    }
}
