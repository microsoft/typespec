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
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var constructor in constructors)
        {
            var parameters = constructor.ParameterList.Parameters;
            if (!HasParameterTypeTarget(parameters))
            {
                continue;
            }
            var symbol = model.GetDeclaredSymbol(constructor);
            if (symbol == null)
            {
                continue;
            }
            for (var i = 0; i < parameters.Count && i < symbol.Parameters.Length; i++)
            {
                if (parameters[i].Type is not { } paramType || !SyntaxNodeBuckets.HasGlobalTypeTarget(paramType))
                {
                    continue;
                }
                if (names.TryShorten(paramType, symbol.ContainingNamespace) is { } scalar)
                {
                    edits.Add(paramType, scalar);
                }
                else if (ConstructedTypeNameReduction.TryShortenSignatureWrapper(paramType, symbol.Parameters[i].Type, symbol.ContainingNamespace, model, names) is { } wrapper)
                {
                    edits.Add(paramType, wrapper);
                }
            }
        }
    }

    private static bool HasParameterTypeTarget(SeparatedSyntaxList<ParameterSyntax> parameters)
    {
        foreach (var parameter in parameters)
        {
            if (parameter.Type is { } paramType && SyntaxNodeBuckets.HasGlobalTypeTarget(paramType))
            {
                return true;
            }
        }

        return false;
    }
}
