// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Reduces direct scalar and nullable event-field and explicit event declaration types.</summary>
internal static class EventTypeReductionRule
{
    internal static void CollectEdits(
        List<EventFieldDeclarationSyntax> eventFields,
        List<EventDeclarationSyntax> events,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var eventField in eventFields)
        {
            var variables = eventField.Declaration.Variables;
            if (variables.Count == 0)
            {
                continue;
            }
            var symbols = variables.Select(v => model.GetDeclaredSymbol(v) as IEventSymbol).ToArray();
            if (symbols.Any(s => s is null || s.Type.TypeKind != TypeKind.Delegate))
            {
                continue;
            }
            var ownerNamespace = symbols[0]!.ContainingNamespace;
            var type = eventField.Declaration.Type;
            if (names.TryShorten(type, ownerNamespace) is { } scalar)
            {
                edits.Add(type, scalar);
            }
            else if (type is NullableTypeSyntax nullable &&
                ConstructedTypeNameReduction.TryShortenNullable(nullable, symbols.Select(s => s!.Type).ToArray(), ownerNamespace, model, names) is { } shortenedNullable)
            {
                edits.Add(nullable, shortenedNullable);
            }
        }

        foreach (var eventDecl in events)
        {
            if (eventDecl.ExplicitInterfaceSpecifier != null)
            {
                continue;
            }
            var symbol = model.GetDeclaredSymbol(eventDecl);
            if (symbol == null || symbol.Type.TypeKind != TypeKind.Delegate)
            {
                continue;
            }
            var type = eventDecl.Type;
            if (names.TryShorten(type, symbol.ContainingNamespace) is { } scalar)
            {
                edits.Add(type, scalar);
            }
            else if (type is NullableTypeSyntax nullable &&
                ConstructedTypeNameReduction.TryShortenNullable(nullable, [symbol.Type], symbol.ContainingNamespace, model, names) is { } shortenedNullable)
            {
                edits.Add(nullable, shortenedNullable);
            }
        }
    }
}
