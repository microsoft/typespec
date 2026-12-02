// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Proves only the outer name of a constructed generic declaration, preserving its owned arguments.</summary>
internal sealed class GenericTypeNameReduction
{
    private readonly SyntaxNode _root;
    private readonly SemanticModel _model;
    private HashSet<string>? _aliases;
    private readonly bool _allowUnusedNormalImports;
    private ExistingNamespaceImportSafety? _imports;

    internal GenericTypeNameReduction(SyntaxNode root, SemanticModel model,
        ExistingNamespaceImportSafety? imports = null, bool allowUnusedNormalImports = false)
    {
        _root = root;
        _model = model;
        _imports = imports;
        _allowUnusedNormalImports = allowUnusedNormalImports;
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
            HasErrorConstraint(target) && HasDeclarationErrors(original) ||
            !DeclaredContractsMatch(original, target, declaredTypes))
        {
            return null;
        }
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
        if (!SymbolEqualityComparer.Default.Equals(_model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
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
        // Reuse the occurrence-owned identifier and argument nodes; do not reconstruct arguments from symbols.
        var candidate = terminal.WithTriviaFrom(original);
        var originalBinding = _model.GetSpeculativeTypeInfo(original.SpanStart, SyntaxFactory.ParseTypeName(original.ToString()), SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        var candidateBinding = _model.GetSpeculativeTypeInfo(original.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        return SymbolEqualityComparer.IncludeNullability.Equals(target, originalBinding) &&
            SymbolEqualityComparer.IncludeNullability.Equals(originalBinding, candidateBinding) ? candidate : null;
    }

    private bool HasDeclarationErrors(TypeSyntax original)
    {
        // Constraint diagnostics can be attached to a member or parameter name, outside its type span.
        var span = original.Span;
        foreach (var ancestor in original.Ancestors())
        {
            switch (ancestor)
            {
                case FieldDeclarationSyntax field:
                    span = field.Span;
                    goto Check;
                case PropertyDeclarationSyntax property:
                    span = property.Span;
                    goto Check;
                case ParameterSyntax parameter:
                    span = parameter.Span;
                    goto Check;
                case MethodDeclarationSyntax method when method.ReturnType.Span.Contains(original.Span):
                    span = TextSpan.FromBounds(method.ReturnType.SpanStart, method.Identifier.Span.End);
                    goto Check;
                case LocalDeclarationStatementSyntax local:
                    span = local.Span;
                    goto Check;
                case ObjectCreationExpressionSyntax creation:
                    span = creation.Span;
                    goto Check;
            }
        }
    Check:
        return _model.GetDiagnostics(span).Any(d => d.Severity == DiagnosticSeverity.Error);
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

    internal static bool HasErrorConstraint(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => HasErrorConstraint(array.ElementType),
        INamedTypeSymbol named => named.TypeParameters.Any(p =>
            p.HasReferenceTypeConstraint || p.HasValueTypeConstraint || p.HasUnmanagedTypeConstraint ||
            p.HasConstructorConstraint || p.ConstraintTypes.Length > 0) ||
            named.TypeArguments.Any(HasErrorConstraint) ||
            (named.ContainingType is not null && HasErrorConstraint(named.ContainingType)),
        _ => false
    };

    private static bool HasGlobalRoot(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => HasGlobalRoot(qualified.Left),
        AliasQualifiedNameSyntax alias => alias.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword),
        _ => false
    };

    internal static bool ValidType(ITypeSymbol type, bool allowStatic = false) => type switch
    {
        IArrayTypeSymbol array => ValidType(array.ElementType),
        INamedTypeSymbol named => named.TypeKind != TypeKind.Error && !named.IsUnboundGenericType &&
            !named.IsRefLikeType && (allowStatic || !named.IsStatic) &&
            named.TypeArguments.All(arg => ValidType(arg)) &&
            (named.ContainingType is null || ValidType(named.ContainingType, allowStatic: true)),
        ITypeParameterSymbol => true,
        IDynamicTypeSymbol => true,
        _ => false
    };
}
