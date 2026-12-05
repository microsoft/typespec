// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// A narrow, import-independent profile for scalar names in their own namespace.
/// More complicated names remain available to the Roslyn fallback.
/// </summary>
internal sealed class PartialTypeNameReduction
{
    private readonly SemanticModel _model;
    private readonly ExistingNamespaceImportSafety _imports;

    internal PartialTypeNameReduction(SemanticModel model, ExistingNamespaceImportSafety imports)
    {
        _model = model;
        _imports = imports;
    }

    internal NameSyntax? TryShorten(TypeSyntax type, INamespaceSymbol ownerNamespace)
    {
        if (type is not QualifiedNameSyntax original || original.ContainsAnnotations ||
            original.DescendantTrivia().Any(t => original.Span.Contains(t.Span)) ||
            _imports.HasUnsupportedImportDirectives || HasApplicableUsing(original) ||
            _model.GetTypeInfo(original).Type is not INamedTypeSymbol target ||
            target.TypeKind == TypeKind.Error || target.Arity != 0 || target.SpecialType != SpecialType.None ||
            target.ContainingNamespace.ContainingNamespace is not { IsGlobalNamespace: true } ||
            !SymbolEqualityComparer.Default.Equals(target.ContainingNamespace, ownerNamespace))
        {
            return null;
        }

        AliasQualifiedNameSyntax? prefix;
        IdentifierNameSyntax terminal;
        IdentifierNameSyntax? outer = null;
        if (original is { Left: AliasQualifiedNameSyntax direct, Right: IdentifierNameSyntax directTerminal } &&
            target.ContainingType is null)
        {
            prefix = direct;
            terminal = directTerminal;
        }
        else if (original is { Left: QualifiedNameSyntax { Left: AliasQualifiedNameSyntax nestedPrefix, Right: IdentifierNameSyntax nestedOuter }, Right: IdentifierNameSyntax nestedTerminal } &&
            target.ContainingType is { Arity: 0, ContainingType: null, TypeKind: not TypeKind.Error })
        {
            prefix = nestedPrefix;
            outer = nestedOuter;
            terminal = nestedTerminal;
        }
        else
        {
            return null;
        }

        if (prefix.Alias.Identifier.ValueText != "global" || prefix.Name is not IdentifierNameSyntax ns ||
            ns.Identifier.ValueText != target.ContainingNamespace.Name ||
            !PlainIdentifier(ns) || !PlainIdentifier(terminal) || outer is not null && !PlainIdentifier(outer))
        {
            return null;
        }

        // For nested names, Roslyn first tries the leaf, then the containing type.
        // Existing scalar reduction already tries the leaf for top-level types.
        if (outer is not null)
        {
            if (BindsToTarget(terminal, target, original.SpanStart))
            {
                return terminal.WithTriviaFrom(original);
            }
            var nested = SyntaxFactory.QualifiedName(outer.WithoutTrivia(), terminal.WithoutTrivia());
            if (BindsToTarget(nested, target, original.SpanStart))
            {
                return nested.WithTriviaFrom(original);
            }
        }

        // Removing global:: must still bind the first identifier to the actual namespace.
        var first = _model.GetSpeculativeSymbolInfo(original.SpanStart, SyntaxFactory.ParseName(ns.ToString()),
            SpeculativeBindingOption.BindAsTypeOrNamespace).Symbol;
        if (!SymbolEqualityComparer.Default.Equals(first, target.ContainingNamespace))
        {
            return null;
        }
        NameSyntax candidate = outer is null
            ? SyntaxFactory.QualifiedName(ns.WithoutTrivia(), terminal.WithoutTrivia())
            : SyntaxFactory.QualifiedName(SyntaxFactory.QualifiedName(ns.WithoutTrivia(), outer.WithoutTrivia()), terminal.WithoutTrivia());
        return BindsToTarget(candidate, target, original.SpanStart) ? candidate.WithTriviaFrom(original) : null;
    }

    private bool BindsToTarget(NameSyntax candidate, INamedTypeSymbol target, int position) =>
        SymbolEqualityComparer.IncludeNullability.Equals(target,
            _model.GetSpeculativeTypeInfo(position, SyntaxFactory.ParseName(candidate.ToString()),
                SpeculativeBindingOption.BindAsTypeOrNamespace).Type);

    private static bool PlainIdentifier(IdentifierNameSyntax name) =>
        name.Identifier.Text == name.Identifier.ValueText &&
        SyntaxFacts.GetContextualKeywordKind(name.Identifier.ValueText) == SyntaxKind.None;

    private static bool HasApplicableUsing(SyntaxNode node) => node.Ancestors().Any(ancestor => ancestor switch
    {
        CompilationUnitSyntax unit => unit.Usings.Count != 0 || unit.Externs.Count != 0,
        BaseNamespaceDeclarationSyntax ns => ns.Usings.Count != 0 || ns.Externs.Count != 0,
        _ => false
    });
}
