// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Shortens qualified scalar and constructed-generic type names inside generic type argument lists,
/// preserving source-observed expressions, attributes, and cref elements.
/// </summary>
internal static class GenericTypeArgumentReductionRule
{
    internal static void CollectEdits(IReadOnlyList<TypeArgumentListSyntax> argLists, SemanticModel model, QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var argList in argLists)
        {
            if (argList.Ancestors().Any(a => a is AttributeSyntax or CrefSyntax) ||
                StaticMemberReceiverReductionRule.IsSourceObserved(argList, model))
            {
                continue;
            }

            var ownerNamespace = model.GetEnclosingSymbol(argList.SpanStart)?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            foreach (var argument in argList.Arguments)
            {
                if (edits.ContainsKey(argument))
                {
                    continue;
                }

                if (names.TryShorten(argument, ownerNamespace, allowUnusedNormalImport: true) is { } scalarShortened)
                {
                    edits.Add(argument, scalarShortened);
                    continue;
                }

                if (argument is QualifiedNameSyntax { Right: GenericNameSyntax } or AliasQualifiedNameSyntax { Name: GenericNameSyntax } &&
                    model.GetTypeInfo(argument).Type is INamedTypeSymbol argType &&
                    generics.TryShorten(argument, [argType], ownerNamespace, allowUnusedNormalImport: true) is { } genericShortened)
                {
                    edits.Add(argument, genericShortened);
                }
            }
        }
    }
}
