// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Shared binding checks for scalar qualified type names.</summary>
internal sealed class QualifiedTypeNameReduction
{
    private readonly SemanticModel _model;
    private readonly ExistingNamespaceImportSafety _imports;

    internal QualifiedTypeNameReduction(SemanticModel model, ExistingNamespaceImportSafety imports)
    {
        _model = model;
        _imports = imports;
    }

    internal NameSyntax? TryShorten(TypeSyntax type, INamespaceSymbol ownerNamespace)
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
        if (_imports.HasAliasConflict(original, target.Name))
        {
            return null;
        }

        if (!SymbolEqualityComparer.Default.Equals(
            _model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
            _model.Compilation.GetCompilationNamespace(ownerNamespace)) &&
            !_imports.HasUsedOrActivatableImport(original, target.ContainingNamespace))
        {
            return null;
        }

        if (!SyntaxNodeBuckets.TryEscapeIdentifier(target.Name, out var escapedName))
        {
            return null;
        }

        var shortened = SyntaxFactory.ParseName(escapedName);
        var bound = _model.GetSpeculativeTypeInfo(original.SpanStart, shortened, SpeculativeBindingOption.BindAsTypeOrNamespace);
        return SymbolEqualityComparer.Default.Equals(target, bound.Type)
            ? original.CopyAnnotationsTo(shortened.WithTriviaFrom(original)) : null;
    }
}
