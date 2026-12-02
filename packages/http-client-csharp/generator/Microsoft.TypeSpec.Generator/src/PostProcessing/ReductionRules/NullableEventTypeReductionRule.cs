// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct nullable delegate-typed event declarations, never event bodies or uses.</summary>
internal static class NullableEventTypeReductionRule
{
    internal static void CollectEdits(IReadOnlyList<EventFieldDeclarationSyntax> eventFields, IReadOnlyList<EventDeclarationSyntax> eventDeclarations, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var declaration in eventFields)
        {
            if (declaration.Parent is not TypeDeclarationSyntax || declaration.Declaration.Type is not NullableTypeSyntax nullable)
            {
                continue;
            }
            var symbols = declaration.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v)).ToArray();
            if (symbols.Length == 0 || symbols.Any(s => s is not IEventSymbol { Type.TypeKind: TypeKind.Delegate }))
            {
                continue;
            }
            var events = symbols.Cast<IEventSymbol>().ToArray();
            if (NullableTypeNameReduction.TryShorten(nullable, events.Select(e => e.Type).ToArray(),
                events[0].ContainingType.ContainingNamespace, model, names) is { } shortened)
            {
                edits.Add(nullable, shortened);
            }
        }
        foreach (var declaration in eventDeclarations)
        {
            if (declaration.Parent is TypeDeclarationSyntax && declaration.ExplicitInterfaceSpecifier == null &&
                declaration.Type is NullableTypeSyntax nullable &&
                model.GetDeclaredSymbol(declaration) is IEventSymbol { Type.TypeKind: TypeKind.Delegate } owner &&
                NullableTypeNameReduction.TryShorten(nullable, [owner.Type],
                    owner.ContainingType.ContainingNamespace, model, names) is { } shortened)
            {
                edits.Add(nullable, shortened);
            }
        }
    }
}
