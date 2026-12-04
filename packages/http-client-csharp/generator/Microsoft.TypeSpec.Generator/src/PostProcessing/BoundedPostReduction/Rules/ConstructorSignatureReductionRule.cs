// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Reduces direct scalar, array, and nullable constructor parameter types.</summary>
internal static class ConstructorSignatureReductionRule
{
    internal static void CollectEdits(
        List<ConstructorDeclarationSyntax> constructors,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var constructor in constructors)
        {
            var symbol = model.GetDeclaredSymbol(constructor);
            if (symbol == null)
            {
                continue;
            }
            var parameters = constructor.ParameterList.Parameters;
            for (var i = 0; i < parameters.Count && i < symbol.Parameters.Length; i++)
            {
                if (parameters[i].Type is not { } paramType)
                {
                    continue;
                }
                if (names.TryShorten(paramType, symbol.ContainingNamespace) is { } scalar)
                {
                    edits.Add(paramType, scalar);
                }
                else if (generics.TryShorten(paramType, [symbol.Parameters[i].Type], symbol.ContainingNamespace) is { } generic)
                {
                    edits.Add(paramType, generic);
                }
                else if (ConstructedTypeNameReduction.TryShortenSignatureWrapper(paramType, symbol.Parameters[i].Type, symbol.ContainingNamespace, model, names) is { } wrapper)
                {
                    edits.Add(paramType, wrapper);
                }
                else if (paramType is ArrayTypeSyntax or NullableTypeSyntax)
                {
                    ConstructedTypeNameReduction.TryCollectWrappedTypeEdit(
                        paramType, [symbol.Parameters[i].Type], symbol.ContainingNamespace, model, names, generics, edits);
                }
            }
        }
    }
}
