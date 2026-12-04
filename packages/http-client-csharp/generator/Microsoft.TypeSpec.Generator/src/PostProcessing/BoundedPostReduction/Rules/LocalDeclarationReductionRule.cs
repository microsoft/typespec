// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Reduces direct scalar, constructed-generic, array, and nullable local variable declaration types
/// (including <c>using</c> / <c>await using</c> locals across methods, constructors, accessors,
/// operators, local functions, and non-source-observed lambdas).
/// </summary>
internal static class LocalDeclarationReductionRule
{
    internal static void CollectEdits(
        List<LocalDeclarationStatementSyntax> locals,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        Dictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var local in locals)
        {
            if (local.Modifiers.Count != 0 || SourceObservationSafety.IsSourceObserved(local, model))
            {
                continue;
            }

            CollectVariableDeclarationEdits(local.Declaration, model, names, generics, edits);
        }
    }

    internal static void CollectVariableDeclarationEdits(
        VariableDeclarationSyntax declaration,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        var type = declaration.Type;
        if (type.IsVar || edits.ContainsKey(type) || !HasGlobalTypeTarget(type))
        {
            return;
        }

        var ownerNamespace = GetEnclosingNamespace(model, declaration.SpanStart);
        if (ownerNamespace is null)
        {
            return;
        }

        if (names.TryShorten(type, ownerNamespace) is { } scalar)
        {
            edits.Add(type, scalar);
            return;
        }

        var variables = declaration.Variables;
        if (variables.Count == 0)
        {
            return;
        }

        var declaredTypes = new ITypeSymbol[variables.Count];
        for (var i = 0; i < variables.Count; i++)
        {
            if (model.GetDeclaredSymbol(variables[i]) is not ILocalSymbol localSymbol)
            {
                return;
            }
            declaredTypes[i] = localSymbol.Type;
        }

        if (generics.TryShorten(type, declaredTypes, ownerNamespace, allowAnnotatedRefContract: true) is { } generic)
        {
            edits.Add(type, generic);
        }
        else if (type is ArrayTypeSyntax array &&
            ConstructedTypeNameReduction.TryShortenLocalArray(array, declaredTypes, ownerNamespace, model, names) is { } shortenedArray)
        {
            edits.Add(array, shortenedArray);
        }
        else if (type is NullableTypeSyntax nullable &&
            ConstructedTypeNameReduction.TryShortenLocalNullable(nullable, declaredTypes, ownerNamespace, model, names) is { } shortenedNullable)
        {
            edits.Add(nullable, shortenedNullable);
        }
    }

    internal static INamespaceSymbol? GetEnclosingNamespace(SemanticModel model, int position)
    {
        var enclosing = model.GetEnclosingSymbol(position);
        return enclosing is INamespaceSymbol ns ? ns : enclosing?.ContainingNamespace;
    }

    internal static bool HasGlobalTypeTarget(TypeSyntax type) => type switch
    {
        ArrayTypeSyntax array => SyntaxNodeBuckets.HasGlobalRoot(array.ElementType),
        NullableTypeSyntax nullable => SyntaxNodeBuckets.HasGlobalRoot(nullable.ElementType),
        _ => SyntaxNodeBuckets.HasGlobalRoot(type)
    };
}
