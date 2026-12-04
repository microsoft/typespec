// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Shortens qualified scalar and constructed-generic static-member type receivers
/// (e.g. <c>global::Ns.Type.Member</c> to <c>Type.Member</c>, <c>global::Ns.Box&lt;T&gt;.Create()</c>
/// to <c>Box&lt;T&gt;.Create()</c>, and static method groups) while preserving selected static
/// bindings, overload resolution, generic arguments, and source-observed text.
/// </summary>
internal static class StaticMemberReceiverReductionRule
{
    internal static void CollectEdits(
        IReadOnlyList<MemberAccessExpressionSyntax> members,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var member in members)
        {
            if (!member.IsKind(SyntaxKind.SimpleMemberAccessExpression))
            {
                continue;
            }

            var receiver = member.Expression;
            if (edits.ContainsKey(receiver) || receiver.ContainsAnnotations || !SyntaxNodeBuckets.HasGlobalRoot(receiver))
            {
                continue;
            }

            if (member.Ancestors().Any(a => a is AttributeSyntax or CrefSyntax) || SourceObservationSafety.IsSourceObserved(member, model))
            {
                continue;
            }

            var receiverInfo = model.GetSymbolInfo(receiver);
            if (receiverInfo.CandidateReason != CandidateReason.None ||
                receiverInfo.Symbol is not INamedTypeSymbol target ||
                target.TypeKind == TypeKind.Error || target.ContainingType != null || target.IsUnboundGenericType)
            {
                continue;
            }

            var memberInfo = model.GetSymbolInfo(member);
            var resolvedMember = memberInfo.CandidateReason == CandidateReason.None
                ? memberInfo.Symbol
                : memberInfo.CandidateReason == CandidateReason.MemberGroup && memberInfo.CandidateSymbols.Length == 1
                    ? memberInfo.CandidateSymbols[0]
                    : null;
            if (resolvedMember is not { IsStatic: true } originalMember ||
                originalMember is not (IMethodSymbol { MethodKind: MethodKind.Ordinary } or IFieldSymbol or IPropertySymbol))
            {
                continue;
            }

            ExpressionSyntax? candidateReceiver;
            if (target.Arity == 0)
            {
                var isSimple = receiver is MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } or
                    QualifiedNameSyntax { Right: IdentifierNameSyntax } or
                    AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
                if (!isSimple || receiver.DescendantTrivia().Any(t => receiver.Span.Contains(t.Span)))
                {
                    continue;
                }

                candidateReceiver = SyntaxFactory.IdentifierName(
                    SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(target.Name)))
                    .WithTriviaFrom(receiver);
            }
            else
            {
                var terminal = receiver switch
                {
                    MemberAccessExpressionSyntax { Name: GenericNameSyntax generic } => generic,
                    QualifiedNameSyntax { Right: GenericNameSyntax generic } => generic,
                    AliasQualifiedNameSyntax { Name: GenericNameSyntax generic } => generic,
                    _ => null
                };
                if (terminal is null || !GenericTypeNameReduction.ValidType(target, allowStatic: true) ||
                    receiver.DescendantTrivia().Any(t => receiver.Span.Contains(t.Span) &&
                        !(terminal.TypeArgumentList.FullSpan.Contains(t.Span) &&
                            (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))) ||
                    GenericTypeNameReduction.HasErrorConstraint(target) &&
                    model.GetDiagnostics(receiver.Span).Any(d => d.Severity == DiagnosticSeverity.Error))
                {
                    continue;
                }

                var escapedId = SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(target.Name));
                candidateReceiver = terminal.WithIdentifier(escapedId).WithTriviaFrom(receiver);
            }

            if (imports.HasAliasConflict(receiver, target.Name))
            {
                continue;
            }

            var enclosing = model.GetEnclosingSymbol(member.SpanStart);
            var ownerNamespace = enclosing is INamespaceSymbol ns ? ns : enclosing?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            if (!SymbolEqualityComparer.Default.Equals(
                model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
                model.Compilation.GetCompilationNamespace(ownerNamespace)))
            {
                if (!imports.HasUsedOrActivatableImport(receiver, target.ContainingNamespace))
                {
                    continue;
                }
            }

            var specReceiver = model.GetSpeculativeSymbolInfo(
                receiver.SpanStart, candidateReceiver, SpeculativeBindingOption.BindAsExpression);
            if (specReceiver.CandidateReason != CandidateReason.None ||
                specReceiver.Symbol is not INamedTypeSymbol specType ||
                !SymbolEqualityComparer.IncludeNullability.Equals(target, specType))
            {
                continue;
            }

            if (member.Parent is InvocationExpressionSyntax invocation && invocation.Expression == member)
            {
                var origInvInfo = model.GetSymbolInfo(invocation);
                if (origInvInfo.CandidateReason != CandidateReason.None ||
                    origInvInfo.Symbol is not IMethodSymbol origMethod ||
                    model.GetOperation(invocation) is not IInvocationOperation origOp ||
                    !SymbolEqualityComparer.IncludeNullability.Equals(origMethod, origOp.TargetMethod))
                {
                    continue;
                }

                var candidateInvocation = invocation.WithExpression(member.WithExpression(candidateReceiver));
                var specInv = model.GetSpeculativeSymbolInfo(
                    invocation.SpanStart, candidateInvocation, SpeculativeBindingOption.BindAsExpression);
                if (specInv.CandidateReason != CandidateReason.None ||
                    !SymbolEqualityComparer.IncludeNullability.Equals(origMethod, specInv.Symbol))
                {
                    continue;
                }
            }
            else if (originalMember is IFieldSymbol or IPropertySymbol)
            {
                var candidateMember = member.WithExpression(candidateReceiver);
                var specMember = model.GetSpeculativeSymbolInfo(
                    member.SpanStart, candidateMember, SpeculativeBindingOption.BindAsExpression);
                if (specMember.CandidateReason != CandidateReason.None ||
                    !SymbolEqualityComparer.IncludeNullability.Equals(originalMember, specMember.Symbol))
                {
                    continue;
                }
            }
            else if (originalMember is IMethodSymbol origMethodGroup)
            {
                var candidateMember = member.WithExpression(candidateReceiver);
                var specMember = model.GetSpeculativeSymbolInfo(
                    member.SpanStart, candidateMember, SpeculativeBindingOption.BindAsExpression);
                var matchesMethodGroup =
                    (specMember.CandidateReason == CandidateReason.None &&
                     SymbolEqualityComparer.IncludeNullability.Equals(origMethodGroup, specMember.Symbol)) ||
                    (specMember.CandidateReason is CandidateReason.MemberGroup or CandidateReason.OverloadResolutionFailure &&
                     specMember.CandidateSymbols.Contains(origMethodGroup, SymbolEqualityComparer.IncludeNullability));
                if (!matchesMethodGroup)
                {
                    continue;
                }

                if (member.Parent is ArgumentSyntax arg &&
                    arg.Parent?.Parent is InvocationExpressionSyntax outerInvocation)
                {
                    var origOuterInfo = model.GetSymbolInfo(outerInvocation);
                    if (origOuterInfo.CandidateReason != CandidateReason.None ||
                        origOuterInfo.Symbol is not IMethodSymbol origOuterMethod)
                    {
                        continue;
                    }

                    var candidateOuter = outerInvocation.ReplaceNode(receiver, candidateReceiver);
                    var specOuter = model.GetSpeculativeSymbolInfo(
                        outerInvocation.SpanStart, candidateOuter, SpeculativeBindingOption.BindAsExpression);
                    if (specOuter.CandidateReason != CandidateReason.None ||
                        !SymbolEqualityComparer.IncludeNullability.Equals(origOuterMethod, specOuter.Symbol))
                    {
                        continue;
                    }
                }
            }
            else
            {
                continue;
            }

            edits.Add(receiver, candidateReceiver);
        }
    }

    internal static void CollectNameOfEdits(
        IReadOnlyList<InvocationExpressionSyntax> nameOfExpressions,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var invocation in nameOfExpressions)
        {
            if (SourceObservationSafety.IsSourceObserved(invocation, model) ||
                model.GetOperation(invocation) is not INameOfOperation origOp ||
                origOp.ConstantValue is not { HasValue: true, Value: string origName })
            {
                continue;
            }

            var argExpr = invocation.ArgumentList.Arguments[0].Expression;
            if (edits.ContainsKey(argExpr) || argExpr.ContainsAnnotations)
            {
                continue;
            }

            var enclosing = model.GetEnclosingSymbol(invocation.SpanStart);
            var ownerNamespace = enclosing is INamespaceSymbol ns ? ns : enclosing?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            // Case 1: nameof(global::Ns.Type) -> nameof(Type)
            var argInfo = model.GetSymbolInfo(argExpr);
            if (argInfo.CandidateReason == CandidateReason.None &&
                argInfo.Symbol is INamedTypeSymbol targetType &&
                targetType.TypeKind != TypeKind.Error && targetType.Arity == 0 && targetType.ContainingType == null &&
                targetType.Name == origName)
            {
                var isSimple = argExpr is MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } or
                    QualifiedNameSyntax { Right: IdentifierNameSyntax } or
                    AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
                if (!isSimple || argExpr.DescendantTrivia().Any(t => argExpr.Span.Contains(t.Span)) ||
                    imports.HasAliasConflict(argExpr, targetType.Name))
                {
                    continue;
                }

                if (!SymbolEqualityComparer.Default.Equals(
                    model.Compilation.GetCompilationNamespace(targetType.ContainingNamespace),
                    model.Compilation.GetCompilationNamespace(ownerNamespace)) &&
                    !imports.HasUsedOrActivatableImport(argExpr, targetType.ContainingNamespace))
                {
                    continue;
                }

                var candidate = SyntaxFactory.IdentifierName(
                    SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(targetType.Name)))
                    .WithTriviaFrom(argExpr);
                var spec = model.GetSpeculativeSymbolInfo(
                    argExpr.SpanStart, candidate, SpeculativeBindingOption.BindAsExpression);
                if (spec.CandidateReason == CandidateReason.None &&
                    spec.Symbol is INamedTypeSymbol specType &&
                    SymbolEqualityComparer.IncludeNullability.Equals(targetType, specType))
                {
                    edits.Add(argExpr, candidate);
                }
                continue;
            }

            // Case 2: nameof(global::Ns.Type.Member) -> nameof(Type.Member)
            if (argExpr is MemberAccessExpressionSyntax member &&
                member.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                !edits.ContainsKey(member.Expression) &&
                !member.Expression.ContainsAnnotations &&
                SyntaxNodeBuckets.HasGlobalRoot(member.Expression))
            {
                var receiver = member.Expression;
                var isSimple = receiver is MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } or
                    QualifiedNameSyntax { Right: IdentifierNameSyntax } or
                    AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
                if (!isSimple || receiver.DescendantTrivia().Any(t => receiver.Span.Contains(t.Span)))
                {
                    continue;
                }

                var receiverInfo = model.GetSymbolInfo(receiver);
                if (receiverInfo.CandidateReason != CandidateReason.None ||
                    receiverInfo.Symbol is not INamedTypeSymbol receiverType ||
                    receiverType.TypeKind == TypeKind.Error || receiverType.Arity != 0 || receiverType.ContainingType != null ||
                    imports.HasAliasConflict(receiver, receiverType.Name))
                {
                    continue;
                }

                if (!SymbolEqualityComparer.Default.Equals(
                    model.Compilation.GetCompilationNamespace(receiverType.ContainingNamespace),
                    model.Compilation.GetCompilationNamespace(ownerNamespace)) &&
                    !imports.HasUsedOrActivatableImport(receiver, receiverType.ContainingNamespace))
                {
                    continue;
                }

                var candidateReceiver = SyntaxFactory.IdentifierName(
                    SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(receiverType.Name)))
                    .WithTriviaFrom(receiver);
                var specReceiver = model.GetSpeculativeSymbolInfo(
                    receiver.SpanStart, candidateReceiver, SpeculativeBindingOption.BindAsExpression);
                if (specReceiver.CandidateReason == CandidateReason.None &&
                    specReceiver.Symbol is INamedTypeSymbol specType &&
                    SymbolEqualityComparer.IncludeNullability.Equals(receiverType, specType))
                {
                    edits.Add(receiver, candidateReceiver);
                }
            }
        }
    }
}
