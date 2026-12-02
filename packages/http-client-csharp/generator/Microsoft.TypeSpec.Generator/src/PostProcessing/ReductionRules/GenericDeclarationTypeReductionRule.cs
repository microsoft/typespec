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
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        var names = new GenericTypeNameReduction(root, model);
        foreach (var field in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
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
        foreach (var property in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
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
