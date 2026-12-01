// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct field/property nullable wrappers and all associated declaration contracts.</summary>
internal static class NullableDeclarationTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var nullable in root.DescendantNodes().OfType<NullableTypeSyntax>())
        {
            var contracts = GetDeclarationContracts(nullable, model);
            if (contracts is { } declaration &&
                NullableTypeNameReduction.TryShorten(nullable, declaration.Types, declaration.Namespace, model, names) is { } candidate)
            {
                edits.Add(nullable, candidate);
            }
        }
    }

    private static (INamespaceSymbol Namespace, ITypeSymbol[] Types)? GetDeclarationContracts(NullableTypeSyntax nullable, SemanticModel model)
    {
        if (nullable.Parent is VariableDeclarationSyntax { Parent: FieldDeclarationSyntax } variables &&
            ReferenceEquals(variables.Type, nullable))
        {
            var fields = variables.Variables.Select(v => model.GetDeclaredSymbol(v)).ToArray();
            if (fields.Length != 0 && fields.All(s => s is IFieldSymbol))
            {
                return (((IFieldSymbol)fields[0]!).ContainingType.ContainingNamespace,
                    fields.Cast<IFieldSymbol>().Select(f => f.Type).ToArray());
            }
        }
        if (nullable.Parent is PropertyDeclarationSyntax { Parent: TypeDeclarationSyntax, ExplicitInterfaceSpecifier: null } property &&
            ReferenceEquals(property.Type, nullable) && model.GetDeclaredSymbol(property) is IPropertySymbol symbol)
        {
            return (symbol.ContainingType.ContainingNamespace, [symbol.Type]);
        }
        return null;
    }
}
