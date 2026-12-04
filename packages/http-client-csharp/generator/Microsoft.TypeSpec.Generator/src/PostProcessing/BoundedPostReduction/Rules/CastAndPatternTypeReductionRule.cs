// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Shortens bounded cast, <c>as</c>, and type/declaration pattern names only when the enclosing syntax and binding are preserved.</summary>
internal static class CastAndPatternTypeReductionRule
{
    private const int MaxAnchorLength = 4096;

    internal static void CollectEdits(
        IReadOnlyList<TypeSyntax> types,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var original in types)
        {
            if (edits.ContainsKey(original) || original.ContainsAnnotations ||
                SourceObservationSafety.IsSourceObserved(original, model))
            {
                continue;
            }

            if (original.Parent is not (CastExpressionSyntax or BinaryExpressionSyntax or TypePatternSyntax or DeclarationPatternSyntax))
            {
                continue;
            }

            var target = model.GetTypeInfo(original).Type as INamedTypeSymbol;
            var owner = model.GetEnclosingSymbol(original.SpanStart)?.ContainingNamespace;
            if (target is null || owner is null || target.TypeKind == TypeKind.Error)
            {
                continue;
            }

            if (target.Arity > 0 &&
                original.DescendantNodes().OfType<TypeArgumentListSyntax>()
                    .SelectMany(list => list.Arguments).Any(SyntaxNodeBuckets.HasGlobalRoot))
            {
                continue;
            }

            var candidate = target.Arity == 0
                ? names.TryShorten(original, owner)
                : generics.TryShorten(original, [target], owner);
            if (candidate is null)
            {
                continue;
            }

            // Speculate in a bounded enclosing statement, expression body, or initializer.
            // Reparse its emitted text first: syntax replacement alone cannot detect cast
            // versus parenthesized-expression or type-versus-constant pattern grammar changes.
            var anchor = FindBoundedAnchor(original);
            if (anchor is null)
            {
                continue;
            }

            var annotation = new SyntaxAnnotation();
            var replacement = candidate.WithAdditionalAnnotations(annotation);
            var changed = anchor.ReplaceNode(original, replacement);
            var options = (CSharpParseOptions)original.SyntaxTree.Options;
            SemanticModel? speculative = null;
            var valid = changed switch
            {
                IfStatementSyntax ifStatement => TrySpeculateIfCondition(anchor.SpanStart, ifStatement, options, model, out speculative, out changed),
                StatementSyntax statement =>
                    SyntaxFactory.ParseStatement(statement.ToFullString(), options: options).IsEquivalentTo(statement) &&
                    model.TryGetSpeculativeSemanticModel(anchor.SpanStart, statement, out speculative),
                ArrowExpressionClauseSyntax arrow =>
                    SyntaxFactory.ParseExpression(arrow.Expression.ToFullString(), options: options).IsEquivalentTo(arrow.Expression) &&
                    model.TryGetSpeculativeSemanticModel(anchor.SpanStart, arrow, out speculative),
                EqualsValueClauseSyntax initializer =>
                    SyntaxFactory.ParseExpression(initializer.Value.ToFullString(), options: options).IsEquivalentTo(initializer.Value) &&
                    model.TryGetSpeculativeSemanticModel(anchor.SpanStart, initializer, out speculative),
                _ => false
            };
            if (!valid || speculative is null)
            {
                continue;
            }

            var changedType = changed.GetAnnotatedNodes(annotation).OfType<TypeSyntax>().SingleOrDefault();
            if (changedType?.Parent is null ||
                !changedType.Parent.IsKind(original.Parent.Kind()) ||
                !SymbolEqualityComparer.IncludeNullability.Equals(target, speculative.GetTypeInfo(changedType).Type))
            {
                continue;
            }

            if (!OperationsMatch(model.GetOperation(original.Parent), speculative.GetOperation(changedType.Parent)))
            {
                continue;
            }

            edits.Add(original, candidate);
        }
    }

    private static SyntaxNode? FindBoundedAnchor(TypeSyntax original)
    {
        foreach (var ancestor in original.Ancestors())
        {
            switch (ancestor)
            {
                case ReturnStatementSyntax:
                case ExpressionStatementSyntax:
                case LocalDeclarationStatementSyntax:
                case ThrowStatementSyntax:
                case YieldStatementSyntax:
                case ArrowExpressionClauseSyntax:
                    return ancestor.Span.Length <= MaxAnchorLength ? ancestor : null;
                case EqualsValueClauseSyntax when ancestor.Parent?.Parent is not VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax }:
                    return ancestor.Span.Length <= MaxAnchorLength ? ancestor : null;
                case IfStatementSyntax ifStatement when ifStatement.Condition.Span.Contains(original.Span):
                    return ifStatement.Condition.Span.Length <= MaxAnchorLength ? ifStatement : null;
                case StatementSyntax:
                    // Avoid reparsing large compound statements (e.g. switch/for/try); leave to Roslyn fallback.
                    return null;
            }
        }
        return null;
    }

    private static bool TrySpeculateIfCondition(
        int position,
        IfStatementSyntax ifStatement,
        CSharpParseOptions options,
        SemanticModel model,
        out SemanticModel? speculative,
        out SyntaxNode changed)
    {
        var minimalIf = ifStatement
            .WithStatement(SyntaxFactory.Block())
            .WithElse(null);
        changed = minimalIf;
        if (!SyntaxFactory.ParseExpression(minimalIf.Condition.ToFullString(), options: options).IsEquivalentTo(minimalIf.Condition))
        {
            speculative = null;
            return false;
        }
        return model.TryGetSpeculativeSemanticModel(position, minimalIf, out speculative);
    }

    private static bool OperationsMatch(IOperation? before, IOperation? after)
    {
        if (before is null || after is null || before.Kind != after.Kind)
        {
            return false;
        }

        return before switch
        {
            IConversionOperation beforeCast when after is IConversionOperation afterCast =>
                beforeCast.Operand.Type?.TypeKind != TypeKind.Error &&
                beforeCast.IsChecked == afterCast.IsChecked &&
                beforeCast.IsTryCast == afterCast.IsTryCast &&
                beforeCast.Conversion.Equals(afterCast.Conversion) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeCast.Type, afterCast.Type) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeCast.OperatorMethod, afterCast.OperatorMethod) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeCast.Operand.Type, afterCast.Operand.Type),

            IIsTypeOperation beforeIs when after is IIsTypeOperation afterIs =>
                beforeIs.ValueOperand.Type?.TypeKind != TypeKind.Error &&
                beforeIs.IsNegated == afterIs.IsNegated &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeIs.Type, afterIs.Type) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeIs.TypeOperand, afterIs.TypeOperand) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeIs.ValueOperand.Type, afterIs.ValueOperand.Type),

            ITypePatternOperation beforePattern when after is ITypePatternOperation afterPattern =>
                beforePattern.InputType?.TypeKind != TypeKind.Error &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforePattern.MatchedType, afterPattern.MatchedType) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforePattern.InputType, afterPattern.InputType) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforePattern.NarrowedType, afterPattern.NarrowedType),

            IDeclarationPatternOperation beforeDecl when after is IDeclarationPatternOperation afterDecl =>
                beforeDecl.InputType?.TypeKind != TypeKind.Error &&
                beforeDecl.MatchesNull == afterDecl.MatchesNull &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeDecl.MatchedType, afterDecl.MatchedType) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeDecl.InputType, afterDecl.InputType) &&
                SymbolEqualityComparer.IncludeNullability.Equals(beforeDecl.NarrowedType, afterDecl.NarrowedType) &&
                DeclaredSymbolsMatch(beforeDecl.DeclaredSymbol, afterDecl.DeclaredSymbol),

            _ => false
        };
    }

    private static bool DeclaredSymbolsMatch(ISymbol? before, ISymbol? after)
    {
        if (before is null && after is null)
        {
            return true;
        }
        return before is ILocalSymbol beforeLocal &&
            after is ILocalSymbol afterLocal &&
            beforeLocal.Name == afterLocal.Name &&
            SymbolEqualityComparer.IncludeNullability.Equals(beforeLocal.Type, afterLocal.Type);
    }
}
