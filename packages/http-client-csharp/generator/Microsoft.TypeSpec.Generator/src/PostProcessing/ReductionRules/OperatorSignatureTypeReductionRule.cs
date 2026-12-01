// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects user-defined operator/conversion declaration types, never executable casts or operands.</summary>
internal static class OperatorSignatureTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var declaration in root.DescendantNodes().OfType<OperatorDeclarationSyntax>())
        {
            if (declaration.Parent is not TypeDeclarationSyntax ||
                model.GetDeclaredSymbol(declaration) is not IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } owner ||
                !owner.ExplicitInterfaceImplementations.IsEmpty)
            {
                continue;
            }
            var ownerNamespace = owner.ContainingType.ContainingNamespace;
            if (names.TryShorten(declaration.ReturnType, ownerNamespace) is { } returnType)
            {
                edits.Add(declaration.ReturnType, returnType);
            }
            CollectParameters(declaration.ParameterList, ownerNamespace, names, edits);
        }
        foreach (var declaration in root.DescendantNodes().OfType<ConversionOperatorDeclarationSyntax>())
        {
            if (declaration.Parent is not TypeDeclarationSyntax ||
                model.GetDeclaredSymbol(declaration) is not IMethodSymbol { MethodKind: MethodKind.Conversion } owner ||
                !owner.ExplicitInterfaceImplementations.IsEmpty)
            {
                continue;
            }
            var ownerNamespace = owner.ContainingType.ContainingNamespace;
            if (names.TryShorten(declaration.Type, ownerNamespace) is { } returnType)
            {
                edits.Add(declaration.Type, returnType);
            }
            CollectParameters(declaration.ParameterList, ownerNamespace, names, edits);
        }
    }

    private static void CollectParameters(ParameterListSyntax parameters, INamespaceSymbol ownerNamespace,
        QualifiedTypeNameReduction names, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var parameter in parameters.Parameters)
        {
            if (parameter.Type is { } type && names.TryShorten(type, ownerNamespace) is { } shortened)
            {
                edits.Add(type, shortened);
            }
        }
    }
}
