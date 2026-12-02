// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct array/nullable parameter slots of explicit instance constructors.</summary>
internal static class ConstructorParameterConstructedTypeReductionRule
{
    internal static void CollectEdits(IReadOnlyList<ConstructorDeclarationSyntax> nodes, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var constructor in nodes)
        {
            if (constructor.Parent is not TypeDeclarationSyntax ||
                model.GetDeclaredSymbol(constructor) is not IMethodSymbol { MethodKind: MethodKind.Constructor } owner)
            {
                continue;
            }
            foreach (var parameter in constructor.ParameterList.Parameters)
            {
                if (parameter.Type is { } type && model.GetDeclaredSymbol(parameter) is IParameterSymbol declared &&
                    SymbolEqualityComparer.Default.Equals(declared.ContainingSymbol, owner) &&
                    SignatureWrapperTypeNameReduction.TryShorten(type, declared.Type,
                        owner.ContainingType.ContainingNamespace, model, names) is { } shortened)
                {
                    edits.Add(type, shortened);
                }
            }
        }
    }
}
