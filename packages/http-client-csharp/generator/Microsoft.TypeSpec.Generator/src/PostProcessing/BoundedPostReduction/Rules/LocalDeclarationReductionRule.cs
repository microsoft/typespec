// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Reduces direct scalar, array, and nullable local variable declaration types
/// inside ordinary member methods (excluding lambdas, local functions, and using/await locals).
/// </summary>
internal static class LocalDeclarationReductionRule
{
    internal static void CollectEdits(
        List<LocalDeclarationStatementSyntax> locals,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var local in locals)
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

            var ownerNamespace = owner.ContainingType.ContainingNamespace;
            var type = local.Declaration.Type;
            if (names.TryShorten(type, ownerNamespace) is { } scalar)
            {
                edits.Add(type, scalar);
                continue;
            }

            if (type is not (ArrayTypeSyntax or NullableTypeSyntax) || local.Declaration.Variables.Count == 0)
            {
                continue;
            }
            var symbols = local.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v) as ILocalSymbol).ToArray();
            if (symbols.Any(s => s is null))
            {
                continue;
            }
            var declaredTypes = symbols.Select(s => s!.Type).ToArray();
            if (type is ArrayTypeSyntax array &&
                ConstructedTypeNameReduction.TryShortenLocalArray(array, declaredTypes, ownerNamespace, model, names) is { } shortenedArray)
            {
                edits.Add(array, shortenedArray);
            }
            else if (type is NullableTypeSyntax nullable &&
                ConstructedTypeNameReduction.TryShortenLocalNullable(nullable, declaredTypes, ownerNamespace, model, names) is { } shortenedNullable)
            {
                edits.Add(nullable, shortenedNullable);
            }
        }
    }
}
