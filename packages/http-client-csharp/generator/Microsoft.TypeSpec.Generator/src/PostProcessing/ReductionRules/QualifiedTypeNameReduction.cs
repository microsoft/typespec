// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Shared binding checks for the currently supported declaration type roles.</summary>
internal sealed class QualifiedTypeNameReduction
{
    private readonly SyntaxNode _root;
    private readonly SemanticModel _model;
    private HashSet<string>? _aliases;
    private readonly bool _allowUnusedNormalImports;
    private ExistingNamespaceImportSafety? _imports;

    internal QualifiedTypeNameReduction(SyntaxNode root, SemanticModel model,
        ExistingNamespaceImportSafety? imports = null, bool allowUnusedNormalImports = false)
    {
        _root = root;
        _model = model;
        _imports = imports;
        _allowUnusedNormalImports = allowUnusedNormalImports;
    }

    internal NameSyntax? TryShorten(TypeSyntax type, INamespaceSymbol ownerNamespace, bool allowUnusedNormalImport = false)
    {
        NameSyntax? original = type switch
        {
            QualifiedNameSyntax { Right: IdentifierNameSyntax } qualified => qualified,
            AliasQualifiedNameSyntax { Name: IdentifierNameSyntax } alias => alias,
            _ => null
        };
        if (original == null || original.ContainsAnnotations ||
            !SyntaxNodeBuckets.HasGlobalRoot(original) ||
            original.DescendantTrivia().Any(t => original.Span.Contains(t.Span)))
        {
            return null;
        }

        if (_model.GetTypeInfo(original).Type is not INamedTypeSymbol target ||
            target.TypeKind == TypeKind.Error || target.Arity != 0 || target.ContainingType != null)
        {
            return null;
        }

        // Even an alias for the same type can change import usage/diagnostics.
        _imports ??= new ExistingNamespaceImportSafety(_root, _model);
        if (!_imports.HasNoAliasesOrExternsInCompilation)
        {
            _aliases ??= _root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Where(u => u.Alias != null).Select(u => u.Alias!.Name.Identifier.ValueText).ToHashSet();
            if (_aliases.Contains(target.Name) ||
                _model.LookupNamespacesAndTypes(original.SpanStart, name: target.Name).Any(s => s is IAliasSymbol))
            {
                return null;
            }
        }

        if (!SymbolEqualityComparer.Default.Equals(
            _model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
            _model.Compilation.GetCompilationNamespace(ownerNamespace)))
        {
            _imports ??= new ExistingNamespaceImportSafety(_root, _model);
            var allowed = (allowUnusedNormalImport || _allowUnusedNormalImports)
                ? _imports.HasUsedOrActivatableImport(original, target.ContainingNamespace)
                : _imports.HasUsedImport(original, target.ContainingNamespace);
            if (!allowed)
            {
                return null;
            }
        }

        var spelling = SyntaxFacts.GetKeywordKind(target.Name) != SyntaxKind.None ||
            SyntaxFacts.GetContextualKeywordKind(target.Name) != SyntaxKind.None ? "@" + target.Name : target.Name;
        var shortened = SyntaxFactory.ParseName(spelling);
        var bound = _model.GetSpeculativeTypeInfo(original.SpanStart, shortened, SpeculativeBindingOption.BindAsTypeOrNamespace);
        return SymbolEqualityComparer.Default.Equals(target, bound.Type)
            ? original.CopyAnnotationsTo(shortened.WithTriviaFrom(original)) : null;
    }
}
