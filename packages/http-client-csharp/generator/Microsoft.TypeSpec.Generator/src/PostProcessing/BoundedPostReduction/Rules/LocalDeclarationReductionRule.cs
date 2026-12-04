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
            var type = local.Declaration.Type;
            if (!HasGlobalTypeTarget(type))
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
            if (names.TryShorten(type, ownerNamespace) is { } scalar)
            {
                edits.Add(type, scalar);
                continue;
            }

            var variables = local.Declaration.Variables;
            if (type is not (ArrayTypeSyntax or NullableTypeSyntax) || variables.Count == 0)
            {
                continue;
            }
            var declaredTypes = new ITypeSymbol[variables.Count];
            var allResolved = true;
            for (var i = 0; i < variables.Count; i++)
            {
                if (model.GetDeclaredSymbol(variables[i]) is not ILocalSymbol localSymbol)
                {
                    allResolved = false;
                    break;
                }
                declaredTypes[i] = localSymbol.Type;
            }
            if (!allResolved)
            {
                continue;
            }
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

    private static bool HasGlobalTypeTarget(TypeSyntax type) => type switch
    {
        ArrayTypeSyntax array => SyntaxNodeBuckets.HasGlobalRoot(array.ElementType),
        NullableTypeSyntax nullable => SyntaxNodeBuckets.HasGlobalRoot(nullable.ElementType),
        _ => SyntaxNodeBuckets.HasGlobalRoot(type)
    };
}
