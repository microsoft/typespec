// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Proves only the outer name of a constructed generic declaration, preserving its owned arguments.</summary>
internal sealed class GenericTypeNameReduction
{
    private readonly SemanticModel _model;
    private readonly ExistingNamespaceImportSafety _imports;

    internal GenericTypeNameReduction(SemanticModel model, ExistingNamespaceImportSafety imports)
    {
        _model = model;
        _imports = imports;
    }

    internal NameSyntax? TryShorten(TypeSyntax original, ITypeSymbol[] declaredTypes, INamespaceSymbol ownerNamespace)
    {
        if (declaredTypes.Length == 0 ||
            _model.GetTypeInfo(original).Type is not INamedTypeSymbol target ||
            !DeclaredContractsMatch(original, target, declaredTypes))
        {
            return null;
        }
        return TryShortenCore(original, target, ownerNamespace, normalizeTopLevelNullability: false);
    }

    /// <summary>
    /// Shortens a constructed generic outer name in type-reference contexts (explicit interfaces,
    /// base types, type constraints, wrapped elements, tuple elements) where top-level nullability
    /// is determined by enclosing syntax rather than a declared symbol contract.
    /// </summary>
    internal NameSyntax? TryShortenTypeReference(TypeSyntax original, INamedTypeSymbol target, INamespaceSymbol ownerNamespace) =>
        TryShortenCore(original, target, ownerNamespace, normalizeTopLevelNullability: true);

    private NameSyntax? TryShortenCore(
        TypeSyntax original,
        INamedTypeSymbol target,
        INamespaceSymbol ownerNamespace,
        bool normalizeTopLevelNullability)
    {
        var terminal = original switch
        {
            QualifiedNameSyntax { Right: GenericNameSyntax name } => name,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax name } => name,
            _ => null
        };
        if (terminal is null || original.ContainsAnnotations ||
            !SyntaxNodeBuckets.HasGlobalRoot(original) ||
            original.DescendantTrivia().Any(t => original.Span.Contains(t.Span) &&
                !(terminal.TypeArgumentList.FullSpan.Contains(t.Span) &&
                    (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))) ||
            target.Arity == 0 || target.IsUnboundGenericType || target.ContainingType != null || !ValidType(target) ||
            HasErrorConstraint(target) && HasDeclarationErrors(original))
        {
            return null;
        }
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
        // Reuse the occurrence-owned identifier and argument nodes; do not reconstruct arguments from symbols.
        var candidate = terminal.WithTriviaFrom(original);
        var originalBinding = _model.GetSpeculativeTypeInfo(original.SpanStart, SyntaxFactory.ParseTypeName(original.ToString()), SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        var candidateBinding = _model.GetSpeculativeTypeInfo(original.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        if (originalBinding is null)
        {
            return null;
        }
        var expectedTarget = normalizeTopLevelNullability
            ? target.WithNullableAnnotation(originalBinding.NullableAnnotation)
            : target;
        return SymbolEqualityComparer.IncludeNullability.Equals(expectedTarget, originalBinding) &&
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
                case IndexerDeclarationSyntax indexer when indexer.Type.Span.Contains(original.Span):
                    span = TextSpan.FromBounds(indexer.Type.SpanStart, indexer.ParameterList.Span.End);
                    goto Check;
                case DelegateDeclarationSyntax delegateDecl:
                    span = delegateDecl.Span;
                    goto Check;
                case EventFieldDeclarationSyntax eventField:
                    span = eventField.Span;
                    goto Check;
                case EventDeclarationSyntax eventDecl when eventDecl.Type.Span.Contains(original.Span):
                    span = TextSpan.FromBounds(eventDecl.Type.SpanStart, eventDecl.Identifier.Span.End);
                    goto Check;
                case OperatorDeclarationSyntax op when op.ReturnType.Span.Contains(original.Span):
                    span = TextSpan.FromBounds(op.ReturnType.SpanStart, op.ParameterList.Span.End);
                    goto Check;
                case ConversionOperatorDeclarationSyntax conv when conv.Type.Span.Contains(original.Span):
                    span = TextSpan.FromBounds(conv.Type.SpanStart, conv.ParameterList.Span.End);
                    goto Check;
                case SimpleBaseTypeSyntax baseType:
                    span = baseType.Span;
                    goto Check;
                case TypeConstraintSyntax constraint:
                    span = constraint.Span;
                    goto Check;
            }
        }
        Check:
        return _model.GetDiagnostics(span).Any(d => d.Severity == DiagnosticSeverity.Error);
    }

    private bool DeclaredContractsMatch(TypeSyntax original, INamedTypeSymbol target, ITypeSymbol[] declaredTypes)
    {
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
