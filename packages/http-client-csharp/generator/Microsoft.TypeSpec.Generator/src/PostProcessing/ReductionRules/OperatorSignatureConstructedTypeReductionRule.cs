// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct array/nullable user-defined operator/conversion signature slots, never executable casts.</summary>
internal static class OperatorSignatureConstructedTypeReductionRule
{
    internal static void CollectEdits(IReadOnlyList<OperatorDeclarationSyntax> operators, IReadOnlyList<ConversionOperatorDeclarationSyntax> conversions, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var declaration in operators.Cast<BaseMethodDeclarationSyntax>().Concat(conversions))
        {
            var slot = declaration switch
            {
                OperatorDeclarationSyntax { ExplicitInterfaceSpecifier: null } op => (Type: op.ReturnType, Kind: MethodKind.UserDefinedOperator),
                ConversionOperatorDeclarationSyntax { ExplicitInterfaceSpecifier: null } conversion => (Type: conversion.Type, Kind: MethodKind.Conversion),
                _ => (Type: (TypeSyntax?)null, Kind: MethodKind.Ordinary)
            };
            if (slot.Type is null || declaration.Parent is not TypeDeclarationSyntax ||
                model.GetDeclaredSymbol(declaration) is not IMethodSymbol owner || owner.MethodKind != slot.Kind ||
                !owner.ExplicitInterfaceImplementations.IsEmpty)
            {
                continue;
            }
            var ownerNamespace = owner.ContainingType.ContainingNamespace;
            Add(slot.Type, owner.ReturnType, ownerNamespace, model, names, edits);
            foreach (var parameter in declaration.ParameterList.Parameters)
            {
                if (parameter.Type is { } type && model.GetDeclaredSymbol(parameter) is IParameterSymbol declared &&
                    SymbolEqualityComparer.Default.Equals(declared.ContainingSymbol, owner) &&
                    declared.Ordinal < owner.Parameters.Length &&
                    SymbolEqualityComparer.Default.Equals(declared, owner.Parameters[declared.Ordinal]))
                {
                    Add(type, declared.Type, ownerNamespace, model, names, edits);
                }
            }
        }
    }

    private static void Add(TypeSyntax type, ITypeSymbol declaredType, INamespaceSymbol ownerNamespace,
        SemanticModel model, QualifiedTypeNameReduction names, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (SignatureWrapperTypeNameReduction.TryShorten(type, declaredType, ownerNamespace, model, names) is { } shortened)
        {
            edits.Add(type, shortened);
        }
    }
}
