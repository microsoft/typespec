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
/// Removes redundant enclosing-type and base-class static qualifiers
/// (e.g. <c>Foo.Validate(id)</c> or <c>global::Ns.Foo.Validate(id)</c> inside <c>class Foo</c>
/// or a derived class) while preserving shadowed members, Color-Color access, CS0135 block
/// invariants, trivia, annotations, and source-observed expressions.
/// </summary>
internal static class EnclosingStaticQualifierReductionRule
{
    internal static void CollectEdits(
        IReadOnlyList<MemberAccessExpressionSyntax> members,
        SemanticModel model,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var member in members)
        {
            if (!member.IsKind(SyntaxKind.SimpleMemberAccessExpression) ||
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

            if (member.Name.Identifier.Text == "await" && IsInsideAsyncCallable(member))
            {
                continue;
            }

            var receiver = member.Expression;
            var receiverInfo = model.GetSymbolInfo(receiver);
            if (receiverInfo.CandidateReason != CandidateReason.None ||
                receiverInfo.Symbol is not INamedTypeSymbol receiverType ||
                receiverType.TypeKind == TypeKind.Error ||
                receiverType.Arity != 0 ||
                receiverType.ContainingType != null)
            {
                continue;
            }

            var enclosingSymbol = model.GetEnclosingSymbol(member.SpanStart);
            var enclosingType = enclosingSymbol as INamedTypeSymbol ?? enclosingSymbol?.ContainingType;
            if (!IsEnclosingOrBaseClassType(receiverType, enclosingType))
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
                originalMember is not (IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary }))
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

                if (member.Parent is MemberAccessExpressionSyntax parentAccess &&
                    parentAccess.Expression == member &&
                    !VerifyEnclosingMemberAccess(parentAccess, candidateName, model))
                {
                    continue;
                }

                // Guard invoked delegate-typed fields/properties/events (e.g. `C.nameof(x)` -> `nameof(x)`).
                if (member.Parent is InvocationExpressionSyntax delegateInvocation &&
                    delegateInvocation.Expression == member)
                {
                    var origInvInfo = model.GetSymbolInfo(delegateInvocation);
                    var candidateInvocation = delegateInvocation.WithExpression(candidateName);
                    var specInv = model.GetSpeculativeSymbolInfo(
                        delegateInvocation.SpanStart, candidateInvocation, SpeculativeBindingOption.BindAsExpression);
                    if (origInvInfo.CandidateReason != CandidateReason.None ||
                        origInvInfo.Symbol is null ||
                        specInv.CandidateReason != CandidateReason.None ||
                        !SymbolEqualityComparer.IncludeNullability.Equals(origInvInfo.Symbol, specInv.Symbol))
                    {
                        continue;
                    }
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
                     specMember.CandidateSymbols.Length == 1 &&
                     SymbolEqualityComparer.IncludeNullability.Equals(origMethodGroup, specMember.CandidateSymbols[0]));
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

    private static bool IsEnclosingOrBaseClassType(INamedTypeSymbol receiverType, INamedTypeSymbol? enclosingType)
    {
        for (var current = enclosingType; current != null; current = current.ContainingType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, receiverType))
            {
                return true;
            }

            for (var baseType = current.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(baseType, receiverType))
                {
                    return true;
                }
            }
        }
        return false;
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
        SyntaxNode? declarationSpace = null;
        foreach (var ancestor in node.Ancestors())
        {
            if (ancestor is BaseTypeDeclarationSyntax)
            {
                break;
            }
            if (ancestor is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)
            {
                declarationSpace = ancestor;
            }
        }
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
