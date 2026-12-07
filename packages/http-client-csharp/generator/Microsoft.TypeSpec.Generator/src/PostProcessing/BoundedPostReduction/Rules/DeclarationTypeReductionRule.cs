// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Reduces qualified type names in field and property declarations, including
/// direct scalar types, constructed generic outer names, array elements, and nullable elements.
/// </summary>
internal static class DeclarationTypeReductionRule
{
    internal static void CollectEdits(
        SyntaxNodeBuckets buckets,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (buckets.Fields is not null)
        {
            foreach (var field in buckets.Fields)
            {
                var type = field.Declaration.Type;
                if (!SyntaxNodeBuckets.HasGlobalRoot(type))
                {
                    continue;
                }
                var variables = field.Declaration.Variables;
                if (variables.Count == 0)
                {
                    continue;
                }
                var declaredTypes = new ITypeSymbol[variables.Count];
                INamespaceSymbol? ownerNamespace = null;
                var allResolved = true;
                for (var i = 0; i < variables.Count; i++)
                {
                    if (model.GetDeclaredSymbol(variables[i]) is not IFieldSymbol symbol)
                    {
                        allResolved = false;
                        break;
                    }
                    ownerNamespace ??= symbol.ContainingNamespace;
                    declaredTypes[i] = symbol.Type;
                }
                if (!allResolved || ownerNamespace is null)
                {
                    continue;
                }
                if (names.TryShorten(type, ownerNamespace) is { } scalar)
                {
                    edits.Add(type, scalar);
                }
                else if (generics.TryShorten(type, declaredTypes, ownerNamespace) is { } generic)
                {
                    edits.Add(type, generic);
                }
            }
        }

        if (buckets.Properties is not null)
        {
            foreach (var property in buckets.Properties)
            {
                var type = property.Type;
                if (property.ExplicitInterfaceSpecifier != null || !SyntaxNodeBuckets.HasGlobalRoot(type))
                {
                    continue;
                }
                var symbol = model.GetDeclaredSymbol(property);
                if (symbol is null)
                {
                    continue;
                }
                if (names.TryShorten(type, symbol.ContainingNamespace) is { } scalar)
                {
                    edits.Add(type, scalar);
                }
                else if (GenericTypeNameReduction.IsCandidate(type) &&
                    generics.TryShorten(type, [symbol.Type], symbol.ContainingNamespace) is { } generic)
                {
                    edits.Add(type, generic);
                }
            }
        }

        if (buckets.Arrays is not null)
        {
            foreach (var array in buckets.Arrays)
            {
                if (!SyntaxNodeBuckets.HasGlobalRoot(array.ElementType))
                {
                    continue;
                }
                var ownerNamespace = GetDeclarationOwnerNamespace(array.Parent, model);
                if (ownerNamespace is not null &&
                    ConstructedTypeNameReduction.TryShortenArray(array, ownerNamespace, model, names) is { } shortened)
                {
                    edits.Add(array, shortened);
                }
            }
        }

        if (buckets.Nullables is not null)
        {
            foreach (var nullable in buckets.Nullables)
            {
                if (!SyntaxNodeBuckets.HasGlobalRoot(nullable.ElementType))
                {
                    continue;
                }
                var (declaredTypes, ownerNamespace) = GetDeclarationTarget(nullable.Parent, model);
                if (ownerNamespace is not null &&
                    ConstructedTypeNameReduction.TryShortenNullable(nullable, declaredTypes, ownerNamespace, model, names) is { } shortened)
                {
                    edits.Add(nullable, shortened);
                }
            }
        }
    }

    private static INamespaceSymbol? GetDeclarationOwnerNamespace(
        SyntaxNode? parent,
        SemanticModel model) => parent switch
    {
        VariableDeclarationSyntax { Parent: FieldDeclarationSyntax, Variables: { Count: > 0 } variables } =>
            model.GetDeclaredSymbol(variables[0]) is IFieldSymbol field ? field.ContainingNamespace : null,
        PropertyDeclarationSyntax { ExplicitInterfaceSpecifier: null } property =>
            model.GetDeclaredSymbol(property)?.ContainingNamespace,
        _ => null
    };

    private static (IReadOnlyList<ITypeSymbol> Types, INamespaceSymbol? OwnerNamespace) GetDeclarationTarget(
        SyntaxNode? parent,
        SemanticModel model) => parent switch
    {
        VariableDeclarationSyntax { Parent: FieldDeclarationSyntax, Variables: { Count: > 0 } variables } =>
            variables.Select(v => model.GetDeclaredSymbol(v) as IFieldSymbol).ToArray() is var fields &&
            fields.All(f => f is not null)
                ? (fields.Select(f => f!.Type).ToArray(), fields[0]!.ContainingNamespace)
                : ([], null),
        PropertyDeclarationSyntax { ExplicitInterfaceSpecifier: null } property when model.GetDeclaredSymbol(property) is { } symbol =>
            ([symbol.Type], symbol.ContainingNamespace),
        _ => ([], null)
    };
}
