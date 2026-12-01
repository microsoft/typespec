// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects ordinary member-method signature types, never executable-body types.</summary>
internal static class MethodSignatureTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Parent is not TypeDeclarationSyntax || method.ExplicitInterfaceSpecifier != null ||
                model.GetDeclaredSymbol(method) is not IMethodSymbol owner)
            {
                continue;
            }

            var ownerNamespace = owner.ContainingType.ContainingNamespace;
            if (names.TryShorten(method.ReturnType, ownerNamespace) is { } returnType)
            {
                edits.Add(method.ReturnType, returnType);
            }
            foreach (var parameter in method.ParameterList.Parameters)
            {
                if (parameter.Type is { } type && names.TryShorten(type, ownerNamespace) is { } parameterType)
                {
                    edits.Add(type, parameterType);
                }
            }
        }
    }
}
