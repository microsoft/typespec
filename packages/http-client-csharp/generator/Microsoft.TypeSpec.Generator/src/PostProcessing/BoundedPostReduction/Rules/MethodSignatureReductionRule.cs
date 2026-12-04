// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Reduces qualified return and parameter types (scalar, constructed generic outer names,
/// arrays, and nullables) in method declarations.
/// </summary>
internal static class MethodSignatureReductionRule
{
    internal static void CollectEdits(
        List<MethodDeclarationSyntax> methods,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var method in methods)
        {
            var symbol = model.GetDeclaredSymbol(method);
            if (symbol == null)
            {
                continue;
            }
            var ownerNamespace = symbol.ContainingNamespace;
            ExplicitInterfaceAndIndexerReductionRule.TryCollectExplicitInterfaceEdit(
                method.ExplicitInterfaceSpecifier,
                symbol.ExplicitInterfaceImplementations,
                ownerNamespace,
                model,
                names,
                generics,
                edits);
            TryReduceSignatureType(method.ReturnType, symbol.ReturnType, ownerNamespace, model, names, generics, edits);

            var parameters = method.ParameterList.Parameters;
            for (var i = 0; i < parameters.Count && i < symbol.Parameters.Length; i++)
            {
                if (parameters[i].Type is { } paramType)
                {
                    TryReduceSignatureType(paramType, symbol.Parameters[i].Type, ownerNamespace, model, names, generics, edits);
                }
            }
        }
    }

    private static void TryReduceSignatureType(
        TypeSyntax type,
        ITypeSymbol declaredType,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (names.TryShorten(type, ownerNamespace) is { } scalar)
        {
            edits.Add(type, scalar);
        }
        else if (generics.TryShorten(type, [declaredType], ownerNamespace) is { } generic)
        {
            edits.Add(type, generic);
        }
        else if (ConstructedTypeNameReduction.TryShortenSignatureWrapper(type, declaredType, ownerNamespace, model, names) is { } wrapper)
        {
            edits.Add(type, wrapper);
        }
        else if (type is ArrayTypeSyntax or NullableTypeSyntax)
        {
            ConstructedTypeNameReduction.TryCollectWrappedTypeEdit(
                type, [declaredType], ownerNamespace, model, names, generics, edits);
        }
    }
}
