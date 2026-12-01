// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects named delegate declaration signature types, never anonymous-function types.</summary>
internal static class DelegateSignatureTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var declaration in root.DescendantNodes().OfType<DelegateDeclarationSyntax>())
        {
            if (declaration.Parent is not (CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax) ||
                model.GetDeclaredSymbol(declaration) is not INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: not null } owner)
            {
                continue;
            }
            if (names.TryShorten(declaration.ReturnType, owner.ContainingNamespace) is { } returnType)
            {
                edits.Add(declaration.ReturnType, returnType);
            }
            foreach (var parameter in declaration.ParameterList.Parameters)
            {
                if (parameter.Type is { } type && names.TryShorten(type, owner.ContainingNamespace) is { } shortened)
                {
                    edits.Add(type, shortened);
                }
            }
        }
    }
}
