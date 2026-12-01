// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Selects simple local declaration types directly inside ordinary member methods.
/// Nested callables and implicit-disposal declaration forms require separate source-observation proofs.
/// </summary>
internal static class LocalDeclarationTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var local in root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            if (!local.UsingKeyword.IsKind(SyntaxKind.None) || !local.AwaitKeyword.IsKind(SyntaxKind.None) || local.Modifiers.Count != 0)
            {
                continue;
            }
            var callable = local.Ancestors().FirstOrDefault(n => n is BaseMethodDeclarationSyntax or
                AccessorDeclarationSyntax or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);
            if (callable is not MethodDeclarationSyntax { Parent: TypeDeclarationSyntax, ExplicitInterfaceSpecifier: null } method ||
                model.GetDeclaredSymbol(method) is not IMethodSymbol { MethodKind: MethodKind.Ordinary } owner)
            {
                continue;
            }
            if (names.TryShorten(local.Declaration.Type, owner.ContainingType.ContainingNamespace) is { } shortened)
            {
                edits.Add(local.Declaration.Type, shortened);
            }
        }
    }
}
