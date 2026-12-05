// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Reduces global-rooted type arguments inside TypeArgumentListSyntax (e.g. IList&lt;global::Ns.Foo&gt;,
/// Dictionary&lt;string, global::Ns.Bar&lt;T&gt;&gt;) when speculatively equivalent and not source-observed.
/// </summary>
internal static class GenericTypeArgumentReductionRule
{
    internal static void CollectEdits(
        List<TypeArgumentListSyntax> typeArgumentLists,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        PartialTypeNameReduction partialNames,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var typeArgList in typeArgumentLists)
        {
            if (typeArgList.Parent is GenericNameSyntax &&
                SourceObservationSafety.IsSourceObserved(typeArgList, model))
            {
                continue;
            }

            var ownerNamespace = model.GetEnclosingSymbol(typeArgList.SpanStart)?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            foreach (var argument in typeArgList.Arguments)
            {
                if (edits.ContainsKey(argument) || !SyntaxNodeBuckets.HasGlobalRoot(argument))
                {
                    continue;
                }

                if (names.TryShorten(argument, ownerNamespace) is { } scalarShortened)
                {
                    edits.Add(argument, scalarShortened);
                    continue;
                }

                if (partialNames.TryShorten(argument, ownerNamespace) is { } partialShortened)
                {
                    edits.Add(argument, partialShortened);
                    continue;
                }

                if (argument is QualifiedNameSyntax { Right: GenericNameSyntax } or AliasQualifiedNameSyntax { Name: GenericNameSyntax } &&
                    model.GetTypeInfo(argument).Type is INamedTypeSymbol argType &&
                    generics.TryShorten(argument, [argType], ownerNamespace) is { } genericShortened)
                {
                    edits.Add(argument, genericShortened);
                }
            }
        }
    }
}
