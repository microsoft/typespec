// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct generic field/property types, never their type arguments or executable uses.</summary>
internal static class GenericDeclarationTypeReductionRule
{
    internal static void CollectEdits(IReadOnlyList<FieldDeclarationSyntax> fields, IReadOnlyList<PropertyDeclarationSyntax> properties, SemanticModel model, GenericTypeNameReduction names, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var field in fields)
        {
            if (field.Parent is not TypeDeclarationSyntax || field.Declaration.Variables.Count == 0)
            {
                continue;
            }
            var symbols = field.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v) as IFieldSymbol).ToArray();
            if (symbols.Any(s => s is null))
            {
                continue;
            }
            if (names.TryShorten(field.Declaration.Type, symbols.Select(s => s!.Type).ToArray(), symbols[0]!.ContainingNamespace, allowUnusedNormalImport: true) is { } shortened)
            {
                edits.Add(field.Declaration.Type, shortened);
            }
        }
        foreach (var property in properties)
        {
            if (property.Parent is TypeDeclarationSyntax && property.ExplicitInterfaceSpecifier is null &&
                model.GetDeclaredSymbol(property) is IPropertySymbol { ReturnsByRef: false, ReturnsByRefReadonly: false } symbol &&
                names.TryShorten(property.Type, [symbol.Type], symbol.ContainingNamespace, allowUnusedNormalImport: true) is { } shortened)
            {
                edits.Add(property.Type, shortened);
            }
        }
    }
}
