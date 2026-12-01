// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct field declaration types; does not rewrite the proof tree.</summary>
internal static class FieldTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var field in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
        {
            if (model.GetDeclaredSymbol(field.Declaration.Variables[0]) is IFieldSymbol owner &&
                names.TryShorten(field.Declaration.Type, owner.ContainingType.ContainingNamespace, allowUnusedNormalImport: true) is { } shortened)
            {
                edits.Add(field.Declaration.Type, shortened);
            }
        }
    }
}
