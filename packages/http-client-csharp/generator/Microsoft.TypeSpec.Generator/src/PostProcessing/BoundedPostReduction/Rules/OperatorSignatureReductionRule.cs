// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Reduces direct scalar, array, and nullable operator and conversion-operator signature types.</summary>
internal static class OperatorSignatureReductionRule
{
    internal static void CollectEdits(
        List<OperatorDeclarationSyntax>? operators,
        List<ConversionOperatorDeclarationSyntax>? conversions,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (operators is not null)
        {
            foreach (var op in operators)
            {
                var symbol = model.GetDeclaredSymbol(op);
                if (symbol == null)
                {
                    continue;
                }
                ExplicitInterfaceAndIndexerReductionRule.TryCollectExplicitInterfaceEdit(
                    op.ExplicitInterfaceSpecifier,
                    symbol.ExplicitInterfaceImplementations,
                    symbol.ContainingNamespace,
                    model,
                    names,
                    generics,
                    edits);
                TryReduce(op.ReturnType, symbol.ReturnType, symbol.ContainingNamespace, model, names, generics, edits);
                var parameters = op.ParameterList.Parameters;
                for (var i = 0; i < parameters.Count && i < symbol.Parameters.Length; i++)
                {
                    if (parameters[i].Type is { } paramType)
                    {
                        TryReduce(paramType, symbol.Parameters[i].Type, symbol.ContainingNamespace, model, names, generics, edits);
                    }
                }
            }
        }

        if (conversions is not null)
        {
            foreach (var conversion in conversions)
            {
                var symbol = model.GetDeclaredSymbol(conversion);
                if (symbol == null)
                {
                    continue;
                }
                ExplicitInterfaceAndIndexerReductionRule.TryCollectExplicitInterfaceEdit(
                    conversion.ExplicitInterfaceSpecifier,
                    symbol.ExplicitInterfaceImplementations,
                    symbol.ContainingNamespace,
                    model,
                    names,
                    generics,
                    edits);
                TryReduce(conversion.Type, symbol.ReturnType, symbol.ContainingNamespace, model, names, generics, edits);
                var parameters = conversion.ParameterList.Parameters;
                for (var i = 0; i < parameters.Count && i < symbol.Parameters.Length; i++)
                {
                    if (parameters[i].Type is { } paramType)
                    {
                        TryReduce(paramType, symbol.Parameters[i].Type, symbol.ContainingNamespace, model, names, generics, edits);
                    }
                }
            }
        }
    }

    private static void TryReduce(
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
