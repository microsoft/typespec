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
        foreach (var field in buckets.Fields)
        {
            var variables = field.Declaration.Variables;
            if (variables.Count == 0)
            {
                continue;
            }
            var symbols = variables.Select(v => model.GetDeclaredSymbol(v) as IFieldSymbol).ToArray();
            if (symbols.Any(s => s is null))
            {
                continue;
            }
            var ownerNamespace = symbols[0]!.ContainingNamespace;
            var type = field.Declaration.Type;
            if (names.TryShorten(type, ownerNamespace, allowUnusedNormalImport: true) is { } scalar)
            {
                edits.Add(type, scalar);
            }
            else if (generics.TryShorten(type, symbols.Select(s => s!.Type).ToArray(), ownerNamespace, allowUnusedNormalImport: true) is { } generic)
            {
                edits.Add(type, generic);
            }
        }

        foreach (var property in buckets.Properties)
        {
            if (property.ExplicitInterfaceSpecifier != null)
            {
                continue;
            }
            var symbol = model.GetDeclaredSymbol(property);
            if (symbol is null)
            {
                continue;
            }
            var type = property.Type;
            if (names.TryShorten(type, symbol.ContainingNamespace) is { } scalar)
            {
                edits.Add(type, scalar);
            }
            else if (generics.TryShorten(type, [symbol.Type], symbol.ContainingNamespace, allowUnusedNormalImport: true) is { } generic)
            {
                edits.Add(type, generic);
            }
        }

        foreach (var array in buckets.Arrays)
        {
            var (_, ownerNamespace) = GetDeclarationTarget(array.Parent, model);
            if (ownerNamespace is not null &&
                ConstructedTypeNameReduction.TryShortenArray(array, ownerNamespace, model, names) is { } shortened)
            {
                edits.Add(array, shortened);
            }
        }

        foreach (var nullable in buckets.Nullables)
        {
            var (declaredTypes, ownerNamespace) = GetDeclarationTarget(nullable.Parent, model);
            if (ownerNamespace is not null &&
                ConstructedTypeNameReduction.TryShortenNullable(nullable, declaredTypes, ownerNamespace, model, names) is { } shortened)
            {
                edits.Add(nullable, shortened);
            }
        }
    }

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
