// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Reduces direct scalar, array, and nullable delegate return and parameter types.</summary>
internal static class DelegateSignatureReductionRule
{
    internal static void CollectEdits(
        List<DelegateDeclarationSyntax> delegates,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var declaration in delegates)
        {
            var symbol = model.GetDeclaredSymbol(declaration);
            var invoke = symbol?.DelegateInvokeMethod;
            if (symbol == null || invoke == null)
            {
                continue;
            }
            if (names.TryShorten(declaration.ReturnType, symbol.ContainingNamespace) is { } returnScalar)
            {
                edits.Add(declaration.ReturnType, returnScalar);
            }
            else if (generics.TryShorten(declaration.ReturnType, [invoke.ReturnType], symbol.ContainingNamespace) is { } returnGeneric)
            {
                edits.Add(declaration.ReturnType, returnGeneric);
            }
            else if (ConstructedTypeNameReduction.TryShortenSignatureWrapper(declaration.ReturnType, invoke.ReturnType, symbol.ContainingNamespace, model, names) is { } returnWrapper)
            {
                edits.Add(declaration.ReturnType, returnWrapper);
            }
            else if (declaration.ReturnType is ArrayTypeSyntax or NullableTypeSyntax)
            {
                ConstructedTypeNameReduction.TryCollectWrappedTypeEdit(
                    declaration.ReturnType, [invoke.ReturnType], symbol.ContainingNamespace, model, names, generics, edits);
            }

            var parameters = declaration.ParameterList.Parameters;
            for (var i = 0; i < parameters.Count && i < invoke.Parameters.Length; i++)
            {
                if (parameters[i].Type is not { } paramType)
                {
                    continue;
                }
                if (names.TryShorten(paramType, symbol.ContainingNamespace) is { } paramScalar)
                {
                    edits.Add(paramType, paramScalar);
                }
                else if (generics.TryShorten(paramType, [invoke.Parameters[i].Type], symbol.ContainingNamespace) is { } paramGeneric)
                {
                    edits.Add(paramType, paramGeneric);
                }
                else if (ConstructedTypeNameReduction.TryShortenSignatureWrapper(paramType, invoke.Parameters[i].Type, symbol.ContainingNamespace, model, names) is { } paramWrapper)
                {
                    edits.Add(paramType, paramWrapper);
                }
                else if (paramType is ArrayTypeSyntax or NullableTypeSyntax)
                {
                    ConstructedTypeNameReduction.TryCollectWrappedTypeEdit(
                        paramType, [invoke.Parameters[i].Type], symbol.ContainingNamespace, model, names, generics, edits);
                }
            }
        }
    }
}
