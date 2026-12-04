// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Reduces direct scalar and nullable event-field and explicit event declaration types.</summary>
internal static class EventTypeReductionRule
{
    internal static void CollectEdits(
        List<EventFieldDeclarationSyntax>? eventFields,
        List<EventDeclarationSyntax>? events,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (eventFields is not null)
        {
            foreach (var eventField in eventFields)
            {
                var variables = eventField.Declaration.Variables;
                if (variables.Count == 0)
                {
                    continue;
                }
                var declaredTypes = new ITypeSymbol[variables.Count];
                INamespaceSymbol? ownerNamespace = null;
                var allValid = true;
                for (var i = 0; i < variables.Count; i++)
                {
                    if (model.GetDeclaredSymbol(variables[i]) is not IEventSymbol symbol || symbol.Type.TypeKind != TypeKind.Delegate)
                    {
                        allValid = false;
                        break;
                    }
                    ownerNamespace ??= symbol.ContainingNamespace;
                    declaredTypes[i] = symbol.Type;
                }
                if (!allValid || ownerNamespace is null)
                {
                    continue;
                }
                var type = eventField.Declaration.Type;
                if (names.TryShorten(type, ownerNamespace) is { } scalar)
                {
                    edits.Add(type, scalar);
                }
                else if (type is NullableTypeSyntax nullable &&
                    ConstructedTypeNameReduction.TryShortenNullable(nullable, declaredTypes, ownerNamespace, model, names) is { } shortenedNullable)
                {
                    edits.Add(nullable, shortenedNullable);
                }
            }
        }

        if (events is not null)
        {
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
}
