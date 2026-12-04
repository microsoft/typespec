// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Reduces qualified explicit-interface specifiers, indexer declarations (return type,
/// parameter types, and explicit interface specifier), and tuple type element types.
/// </summary>
internal static class ExplicitInterfaceAndIndexerReductionRule
{
    internal static void TryCollectExplicitInterfaceEdit<TSymbol>(
        ExplicitInterfaceSpecifierSyntax? specifier,
        ImmutableArray<TSymbol> explicitImplementations,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
        where TSymbol : ISymbol
    {
        if (specifier is null || edits.ContainsKey(specifier.Name) ||
            specifier.Name.ContainsAnnotations || !SyntaxNodeBuckets.HasGlobalRoot(specifier.Name) ||
            explicitImplementations.Length != 1)
        {
            return;
        }

        var implInterface = explicitImplementations[0].ContainingType;
        if (implInterface is null || implInterface.TypeKind != TypeKind.Interface)
        {
            return;
        }

        var enclosing = model.GetEnclosingSymbol(specifier.SpanStart);
        var ownerType = enclosing as INamedTypeSymbol ?? enclosing?.ContainingType;
        if (ownerType is null || !ownerType.AllInterfaces.Contains(implInterface, SymbolEqualityComparer.Default))
        {
            return;
        }

        if (model.GetTypeInfo(specifier.Name).Type is not INamedTypeSymbol syntaxType ||
            !SymbolEqualityComparer.Default.Equals(implInterface, syntaxType))
        {
            return;
        }

        var shortened = syntaxType.Arity == 0
            ? names.TryShorten(specifier.Name, ownerNamespace)
            : generics.TryShortenTypeReference(specifier.Name, syntaxType, ownerNamespace);
        if (shortened is not null)
        {
            edits.Add(specifier.Name, shortened);
        }
    }

    internal static void CollectIndexerEdits(
        IReadOnlyList<IndexerDeclarationSyntax> indexers,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var indexer in indexers)
        {
            var symbol = model.GetDeclaredSymbol(indexer);
            if (symbol is null)
            {
                continue;
            }

            TryCollectExplicitInterfaceEdit(
                indexer.ExplicitInterfaceSpecifier,
                symbol.ExplicitInterfaceImplementations,
                symbol.ContainingNamespace,
                model,
                names,
                generics,
                edits);

            CollectSignatureTypeEdit(indexer.Type, symbol.Type, symbol.ContainingNamespace, model, names, generics, edits);

            var parameters = indexer.ParameterList.Parameters;
            for (var i = 0; i < parameters.Count && i < symbol.Parameters.Length; i++)
            {
                if (parameters[i].Type is { } paramType)
                {
                    CollectSignatureTypeEdit(paramType, symbol.Parameters[i].Type, symbol.ContainingNamespace, model, names, generics, edits);
                }
            }
        }
    }

    internal static void CollectTupleTypeEdits(
        IReadOnlyList<TupleTypeSyntax> tupleTypes,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var tuple in tupleTypes)
        {
            if (SourceObservationSafety.IsSourceObserved(tuple, model))
            {
                continue;
            }

            var enclosing = model.GetEnclosingSymbol(tuple.SpanStart);
            var ownerNamespace = enclosing is INamespaceSymbol ns ? ns : enclosing?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            foreach (var element in tuple.Elements)
            {
                var elementTypeSyntax = element.Type;
                if (edits.ContainsKey(elementTypeSyntax) || elementTypeSyntax.ContainsAnnotations)
                {
                    continue;
                }

                if (SyntaxNodeBuckets.HasGlobalRoot(elementTypeSyntax))
                {
                    if (model.GetTypeInfo(elementTypeSyntax).Type is not INamedTypeSymbol target ||
                        target.TypeKind == TypeKind.Error || target.IsRefLikeType || target.IsStatic)
                    {
                        continue;
                    }

                    var shortened = target.Arity == 0
                        ? names.TryShorten(elementTypeSyntax, ownerNamespace)
                        : generics.TryShortenTypeReference(elementTypeSyntax, target, ownerNamespace);
                    if (shortened is not null)
                    {
                        edits.Add(elementTypeSyntax, shortened);
                    }
                }
                else if (elementTypeSyntax is ArrayTypeSyntax or NullableTypeSyntax &&
                    model.GetTypeInfo(elementTypeSyntax).Type is { } wrappedType)
                {
                    ConstructedTypeNameReduction.TryCollectWrappedTypeEdit(
                        elementTypeSyntax, [wrappedType], ownerNamespace, model, names, generics, edits);
                }
            }
        }
    }

    internal static void CollectSignatureTypeEdit(
        TypeSyntax typeSyntax,
        ITypeSymbol declaredType,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (edits.ContainsKey(typeSyntax))
        {
            return;
        }

        if (names.TryShorten(typeSyntax, ownerNamespace) is { } scalar)
        {
            edits.Add(typeSyntax, scalar);
        }
        else if (generics.TryShorten(typeSyntax, [declaredType], ownerNamespace) is { } generic)
        {
            edits.Add(typeSyntax, generic);
        }
        else if (typeSyntax is ArrayTypeSyntax or NullableTypeSyntax)
        {
            ConstructedTypeNameReduction.TryCollectWrappedTypeEdit(
                typeSyntax, [declaredType], ownerNamespace, model, names, generics, edits);
        }
    }
}
