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
/// Removes redundant <c>this.</c> qualification on unshadowed instance fields, properties,
/// events, method invocations, and method groups while preserving shadowed members,
/// Color-Color member access, CS0135 block invariants, extension-method calls, trivia,
/// annotations, and source-observed expressions.
/// </summary>
internal static class ThisQualificationReductionRule
{
    internal static void CollectEdits(
        IReadOnlyList<MemberAccessExpressionSyntax> members,
        SemanticModel model,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var member in members)
        {
            if (!member.IsKind(SyntaxKind.SimpleMemberAccessExpression) ||
                member.Expression is not ThisExpressionSyntax ||
                edits.ContainsKey(member) ||
                member.ContainsAnnotations ||
                member.Expression.ContainsAnnotations)
            {
                continue;
            }

            if (member.DescendantTrivia().Any(t => member.Span.Contains(t.Span) && !member.Name.Span.Contains(t.Span)) ||
                member.Ancestors().Any(a => a is AttributeSyntax or CrefSyntax) ||
                SourceObservationSafety.IsSourceObserved(member, model))
            {
                continue;
            }

            // Unescaped `this.await` cannot be rewritten to `await` inside an async callable
            // without synthesizing `@await` (which diverges from native Roslyn).
            if (member.Name.Identifier.Text == "await" && IsInsideAsyncCallable(member))
            {
                continue;
            }

            var memberInfo = model.GetSymbolInfo(member);
            var resolvedMember = memberInfo.CandidateReason == CandidateReason.None
                ? memberInfo.Symbol
                : memberInfo.CandidateReason == CandidateReason.MemberGroup && memberInfo.CandidateSymbols.Length == 1
                    ? memberInfo.CandidateSymbols[0]
                    : null;
            if (resolvedMember is not { IsStatic: false } originalMember ||
                originalMember is not (IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary, IsExtensionMethod: false }))
            {
                continue;
            }

            if (HasConflictingLocalDeclarationInEnclosingSpace(member, member.Name.Identifier.ValueText))
            {
                continue;
            }

            if (member.Name is not (IdentifierNameSyntax or GenericNameSyntax))
            {
                continue;
            }

            var candidateName = member.Name.WithTriviaFrom(member);

            if (member.Parent is InvocationExpressionSyntax invocation && invocation.Expression == member &&
                originalMember is IMethodSymbol)
            {
                var origInvInfo = model.GetSymbolInfo(invocation);
                if (origInvInfo.CandidateReason != CandidateReason.None ||
                    origInvInfo.Symbol is not IMethodSymbol origMethod ||
                    model.GetOperation(invocation) is not IInvocationOperation origOp ||
                    origOp.TargetMethod.IsExtensionMethod ||
                    !SymbolEqualityComparer.IncludeNullability.Equals(origMethod, origOp.TargetMethod))
                {
                    continue;
                }

                var candidateInvocation = invocation.WithExpression(candidateName);
                var specInv = model.GetSpeculativeSymbolInfo(
                    invocation.SpanStart, candidateInvocation, SpeculativeBindingOption.BindAsExpression);
                if (specInv.CandidateReason != CandidateReason.None ||
                    !SymbolEqualityComparer.IncludeNullability.Equals(origMethod, specInv.Symbol))
                {
                    continue;
                }
            }
            else if (originalMember is IFieldSymbol or IPropertySymbol or IEventSymbol)
            {
                var specMember = model.GetSpeculativeSymbolInfo(
                    member.SpanStart, candidateName, SpeculativeBindingOption.BindAsExpression);
                if (specMember.CandidateReason != CandidateReason.None ||
                    !SymbolEqualityComparer.IncludeNullability.Equals(originalMember, specMember.Symbol))
                {
                    continue;
                }

                // Guard C#'s Color-Color rule (e.g. `this.Color.Calc()` vs `Color.Calc()`).
                if (member.Parent is MemberAccessExpressionSyntax parentAccess &&
                    parentAccess.Expression == member &&
                    !VerifyEnclosingMemberAccess(parentAccess, candidateName, model))
                {
                    continue;
                }
            }
            else if (originalMember is IMethodSymbol origMethodGroup)
            {
                var specMember = model.GetSpeculativeSymbolInfo(
                    member.SpanStart, candidateName, SpeculativeBindingOption.BindAsExpression);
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

                    var candidateOuter = outerInvocation.ReplaceNode(member, candidateName);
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

            edits.Add(member, candidateName);
        }
    }

    private static bool VerifyEnclosingMemberAccess(
        MemberAccessExpressionSyntax parentAccess,
        SimpleNameSyntax candidateReceiver,
        SemanticModel model)
    {
        var candidateParentAccess = parentAccess.WithExpression(candidateReceiver);
        if (parentAccess.Parent is InvocationExpressionSyntax parentInvocation &&
            parentInvocation.Expression == parentAccess)
        {
            var origInvInfo = model.GetSymbolInfo(parentInvocation);
            if (origInvInfo.CandidateReason != CandidateReason.None ||
                origInvInfo.Symbol is not IMethodSymbol origMethod ||
                model.GetOperation(parentInvocation) is not IInvocationOperation origOp ||
                !SymbolEqualityComparer.IncludeNullability.Equals(origMethod, origOp.TargetMethod))
            {
                return false;
            }

            var candidateInvocation = parentInvocation.WithExpression(candidateParentAccess);
            var specInv = model.GetSpeculativeSymbolInfo(
                parentInvocation.SpanStart, candidateInvocation, SpeculativeBindingOption.BindAsExpression);
            return specInv.CandidateReason == CandidateReason.None &&
                SymbolEqualityComparer.IncludeNullability.Equals(origMethod, specInv.Symbol);
        }

        var origAccessInfo = model.GetSymbolInfo(parentAccess);
        if (origAccessInfo.CandidateReason != CandidateReason.None || origAccessInfo.Symbol is null)
        {
            return false;
        }

        var specAccess = model.GetSpeculativeSymbolInfo(
            parentAccess.SpanStart, candidateParentAccess, SpeculativeBindingOption.BindAsExpression);
        return specAccess.CandidateReason == CandidateReason.None &&
            SymbolEqualityComparer.IncludeNullability.Equals(origAccessInfo.Symbol, specAccess.Symbol);
    }

    private static bool IsInsideAsyncCallable(SyntaxNode node)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case MethodDeclarationSyntax method:
                    return method.Modifiers.Any(SyntaxKind.AsyncKeyword);
                case LocalFunctionStatementSyntax localFunc:
                    return localFunc.Modifiers.Any(SyntaxKind.AsyncKeyword);
                case AnonymousFunctionExpressionSyntax anon:
                    return anon.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword);
                case BaseMethodDeclarationSyntax or AccessorDeclarationSyntax:
                    return false;
            }
        }
        return false;
    }

    private static bool HasConflictingLocalDeclarationInEnclosingSpace(SyntaxNode node, string name)
    {
        var declarationSpace = node.Ancestors().FirstOrDefault(n =>
            n is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax);
        if (declarationSpace is null)
        {
            return false;
        }

        foreach (var descendant in declarationSpace.DescendantNodes())
        {
            switch (descendant)
            {
                case VariableDeclaratorSyntax v when v.Identifier.ValueText == name:
                case SingleVariableDesignationSyntax d when d.Identifier.ValueText == name:
                case ParameterSyntax p when p.Identifier.ValueText == name:
                case ForEachStatementSyntax fe when fe.Identifier.ValueText == name:
                case CatchDeclarationSyntax c when !c.Identifier.IsKind(SyntaxKind.None) && c.Identifier.ValueText == name:
                case LocalFunctionStatementSyntax lf when lf.Identifier.ValueText == name:
                case FromClauseSyntax fc when fc.Identifier.ValueText == name:
                case LetClauseSyntax lc when lc.Identifier.ValueText == name:
                case JoinClauseSyntax jc when jc.Identifier.ValueText == name:
                case JoinIntoClauseSyntax jic when jic.Identifier.ValueText == name:
                case QueryContinuationSyntax qc when qc.Identifier.ValueText == name:
                    return true;
            }
        }

        return false;
    }
}
