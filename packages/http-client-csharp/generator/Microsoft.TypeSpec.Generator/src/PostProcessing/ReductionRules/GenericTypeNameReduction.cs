// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Proves only the outer name of a constructed generic declaration, preserving its owned arguments.</summary>
internal sealed class GenericTypeNameReduction
{
    private readonly SyntaxNode _root;
    private readonly SemanticModel _model;
    private readonly HashSet<string> _aliases;
    private ExistingNamespaceImportSafety? _imports;

    internal GenericTypeNameReduction(SyntaxNode root, SemanticModel model)
    {
        _root = root;
        _model = model;
        _aliases = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Where(u => u.Alias != null).Select(u => u.Alias!.Name.Identifier.ValueText).ToHashSet();
    }

    internal NameSyntax? TryShorten(TypeSyntax original, ITypeSymbol[] declaredTypes, INamespaceSymbol ownerNamespace,
        bool allowUnusedNormalImport = false)
    {
        var terminal = original switch
        {
            QualifiedNameSyntax { Right: GenericNameSyntax name } => name,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax name } => name,
            _ => null
        };
        if (terminal is null || original.ContainsAnnotations || declaredTypes.Length == 0 ||
            !HasGlobalRoot(original) ||
            original.DescendantTrivia().Any(t => original.Span.Contains(t.Span) &&
                !(terminal.TypeArgumentList.FullSpan.Contains(t.Span) &&
                    (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))) ||
            _model.GetTypeInfo(original).Type is not INamedTypeSymbol target || target.Arity == 0 ||
            target.IsUnboundGenericType || target.ContainingType != null || !ValidType(target) ||
            HasDeclarationErrors(original) ||
            !DeclaredContractsMatch(original, target, declaredTypes) ||
            _aliases.Contains(target.Name) || _model.LookupNamespacesAndTypes(original.SpanStart, name: target.Name).Any(s => s is IAliasSymbol))
        {
            return null;
        }
        if (!SymbolEqualityComparer.Default.Equals(_model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
            _model.Compilation.GetCompilationNamespace(ownerNamespace)))
        {
            _imports ??= new ExistingNamespaceImportSafety(_root, _model);
            if (!_imports.HasUsedImport(original, target.ContainingNamespace) &&
                !(allowUnusedNormalImport && _imports.HasActivatableImport(original, target.ContainingNamespace)))
            {
                return null;
            }
        }
        // Reuse the occurrence-owned identifier and argument nodes; do not reconstruct arguments from symbols.
        var candidate = terminal.WithTriviaFrom(original);
        var originalBinding = _model.GetSpeculativeTypeInfo(original.SpanStart, SyntaxFactory.ParseTypeName(original.ToString()), SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        var candidateBinding = _model.GetSpeculativeTypeInfo(original.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        return SymbolEqualityComparer.IncludeNullability.Equals(target, originalBinding) &&
            SymbolEqualityComparer.IncludeNullability.Equals(originalBinding, candidateBinding) ? candidate : null;
    }

    private bool HasDeclarationErrors(TypeSyntax original)
    {
        // Constraint diagnostics can be attached to a member name, outside its type span.
        var owner = original.Parent switch
        {
            VariableDeclarationSyntax { Parent: FieldDeclarationSyntax field } => (SyntaxNode)field,
            PropertyDeclarationSyntax property => property,
            _ => original
        };
        return _model.GetDiagnostics(owner.Span).Any(d => d.Severity == DiagnosticSeverity.Error);
    }

    private bool DeclaredContractsMatch(TypeSyntax original, INamedTypeSymbol target, ITypeSymbol[] declaredTypes)
    {
        // Roslyn 4.8 type/speculative queries omit the direct named type's top annotation.
        // Prove the actual nonnullable declaration annotation from its kind/context separately.
        // Only that top query artifact is reconciled; nested argument annotations stay significant.
        var annotationsEnabled = (_model.GetNullableContext(original.SpanStart) & NullableContext.AnnotationsEnabled) != 0;
        var expected = target.IsValueType || annotationsEnabled ? NullableAnnotation.NotAnnotated : NullableAnnotation.None;
        return declaredTypes.All(type => type.NullableAnnotation == expected &&
            SymbolEqualityComparer.IncludeNullability.Equals(type.WithNullableAnnotation(target.NullableAnnotation), target));
    }

    private static bool HasGlobalRoot(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => HasGlobalRoot(qualified.Left),
        AliasQualifiedNameSyntax alias => alias.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword),
        _ => false
    };

    private static bool ValidType(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => ValidType(array.ElementType),
        INamedTypeSymbol named => named.TypeKind != TypeKind.Error && !named.IsUnboundGenericType && !named.IsRefLikeType &&
            named.TypeArguments.All(ValidType) && (named.ContainingType is null || ValidType(named.ContainingType)),
        ITypeParameterSymbol => true,
        IDynamicTypeSymbol => true,
        _ => false
    };
}
