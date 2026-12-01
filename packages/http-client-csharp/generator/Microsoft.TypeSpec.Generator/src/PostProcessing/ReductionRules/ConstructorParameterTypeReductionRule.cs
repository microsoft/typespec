// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects explicit instance-constructor parameter types, never initializer arguments.</summary>
internal static class ConstructorParameterTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var constructor in root.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
        {
            if (constructor.Parent is not TypeDeclarationSyntax ||
                model.GetDeclaredSymbol(constructor) is not IMethodSymbol { MethodKind: MethodKind.Constructor } owner)
            {
                continue;
            }
            foreach (var parameter in constructor.ParameterList.Parameters)
            {
                if (parameter.Type is { } type && names.TryShorten(type, owner.ContainingType.ContainingNamespace) is { } shortened)
                {
                    edits.Add(type, shortened);
                }
            }
        }
    }
}
