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
/// Shortens qualified static-member type receivers (e.g. <c>global::Ns.Type.Member</c> to <c>Type.Member</c>)
/// while preserving selected static bindings, generic method arguments, and source-observed text.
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

            var terminal = receiver switch
            {
                MemberAccessExpressionSyntax { Name: IdentifierNameSyntax id } => id,
                QualifiedNameSyntax { Right: IdentifierNameSyntax id } => id,
                AliasQualifiedNameSyntax { Name: IdentifierNameSyntax id } => id,
                _ => null
            };
            if (terminal is null || receiver.DescendantTrivia().Any(t => receiver.Span.Contains(t.Span)))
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
                target.TypeKind == TypeKind.Error || target.Arity != 0 || target.ContainingType != null)
            {
                continue;
            }

            var memberInfo = model.GetSymbolInfo(member);
            if (memberInfo.CandidateReason != CandidateReason.None ||
                memberInfo.Symbol is not { IsStatic: true } originalMember ||
                originalMember is not (IMethodSymbol { MethodKind: MethodKind.Ordinary } or IFieldSymbol or IPropertySymbol))
            {
                continue;
            }

            if (imports.HasAliasConflict(receiver, target.Name))
            {
                continue;
            }

            var ownerNamespace = model.GetEnclosingSymbol(member.SpanStart)?.ContainingNamespace;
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

            if (!SyntaxNodeBuckets.TryEscapeIdentifier(target.Name, out var escapedName))
            {
                continue;
            }
            var candidateReceiver = SyntaxFactory.IdentifierName(escapedName)
                .WithTriviaFrom(receiver);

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
            else
            {
                continue;
            }

            edits.Add(receiver, candidateReceiver);
        }
    }
}
