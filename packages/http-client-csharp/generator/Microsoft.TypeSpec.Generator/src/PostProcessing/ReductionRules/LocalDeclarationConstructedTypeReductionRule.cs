// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct array/nullable locals within ordinary member-method callable boundaries.</summary>
internal static class LocalDeclarationConstructedTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var local in root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            if (!local.UsingKeyword.IsKind(SyntaxKind.None) || !local.AwaitKeyword.IsKind(SyntaxKind.None) ||
                local.Modifiers.Count != 0 || local.AttributeLists.Count != 0 ||
                local.Declaration.Type is not (ArrayTypeSyntax or NullableTypeSyntax))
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
            var declarations = local.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v)).ToArray();
            if (declarations.Length == 0 || declarations.Any(s => s is not ILocalSymbol { RefKind: RefKind.None, IsConst: false }))
            {
                continue;
            }
            var declaredTypes = declarations.Cast<ILocalSymbol>().Select(s => s.Type).ToArray();
            var ownerNamespace = owner.ContainingType.ContainingNamespace;
            TypeSyntax? shortened = local.Declaration.Type switch
            {
                ArrayTypeSyntax array => ArrayTypeNameReduction.TryShortenLocal(array, declaredTypes, ownerNamespace, model, names),
                NullableTypeSyntax nullable => NullableTypeNameReduction.TryShortenLocal(nullable, declaredTypes, ownerNamespace, model, names),
                _ => null
            };
            if (shortened != null)
            {
                edits.Add(local.Declaration.Type, shortened);
            }
        }
    }
}
