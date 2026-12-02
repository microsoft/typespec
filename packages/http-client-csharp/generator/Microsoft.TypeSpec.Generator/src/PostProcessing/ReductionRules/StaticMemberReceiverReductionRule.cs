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
/// Shortens qualified static-member type receivers (e.g. global::Ns.Type.Member -> Type.Member)
/// while preserving selected static bindings, generic method arguments, and source-observed text.
/// Does not eliminate current-type receivers or rewrite bare method groups.
/// </summary>
internal static class StaticMemberReceiverReductionRule
{
    internal static void CollectEdits(SyntaxNode root, IReadOnlyList<MemberAccessExpressionSyntax> members, SemanticModel model, ExistingNamespaceImportSafety imports, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        HashSet<string>? aliases = null;

        foreach (var member in members)
        {
            if (!member.IsKind(SyntaxKind.SimpleMemberAccessExpression))
            {
                continue;
            }

            var receiver = member.Expression;
            if (edits.ContainsKey(receiver) || receiver.ContainsAnnotations || !HasGlobalRoot(receiver))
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

            if (member.Ancestors().Any(a => a is AttributeSyntax or CrefSyntax) || IsSourceObserved(member, model))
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

            if (!imports.HasNoAliasesOrExternsInCompilation)
            {
                aliases ??= root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias != null)
                    .Select(u => u.Alias!.Name.Identifier.ValueText)
                    .ToHashSet();
                if (aliases.Contains(target.Name) ||
                    model.LookupNamespacesAndTypes(receiver.SpanStart, name: target.Name).Any(s => s is IAliasSymbol))
                {
                    continue;
                }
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

            var spelling = SyntaxFacts.GetKeywordKind(target.Name) != SyntaxKind.None ||
                SyntaxFacts.GetContextualKeywordKind(target.Name) != SyntaxKind.None
                ? "@" + target.Name
                : target.Name;
            var candidateReceiver = SyntaxFactory.IdentifierName(spelling).WithTriviaFrom(receiver);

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

    private static bool HasGlobalRoot(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax member => HasGlobalRoot(member.Expression),
        QualifiedNameSyntax qualified => HasGlobalRoot(qualified.Left),
        AliasQualifiedNameSyntax alias => alias.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword),
        _ => false
    };

    internal static bool IsSourceObserved(SyntaxNode member, SemanticModel model)
    {
        foreach (var ancestor in member.Ancestors())
        {
            if (ancestor is InterpolatedStringExpressionSyntax interpolated &&
                (model.GetOperation(interpolated) is IInterpolatedStringHandlerCreationOperation ||
                 model.GetTypeInfo(interpolated).ConvertedType?.SpecialType != SpecialType.System_String))
            {
                return true;
            }

            if (ancestor is ConditionalAccessExpressionSyntax cond && cond.Expression.Span.Contains(member.Span))
            {
                foreach (var condInv in cond.WhenNotNull.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
                {
                    if (model.GetOperation(condInv) is IInvocationOperation condOp &&
                        condOp.TargetMethod.IsExtensionMethod &&
                        HasSourceObservingParameters(condOp.TargetMethod, condOp.Arguments))
                    {
                        return true;
                    }
                }
            }

            if (ancestor is InvocationExpressionSyntax inv)
            {
                var invOp = model.GetOperation(inv);
                if (invOp is INameOfOperation)
                {
                    return true;
                }

                if (invOp is IInvocationOperation invocation &&
                    invocation.TargetMethod.IsExtensionMethod &&
                    inv.Expression is MemberAccessExpressionSyntax extAccess &&
                    extAccess.Expression.Span.Contains(member.Span) &&
                    HasSourceObservingParameters(invocation.TargetMethod, invocation.Arguments))
                {
                    return true;
                }
            }

            if (ancestor is AnonymousFunctionExpressionSyntax lambda &&
                model.GetTypeInfo(lambda).ConvertedType is INamedTypeSymbol converted &&
                converted.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
                "global::System.Linq.Expressions.Expression<TDelegate>")
            {
                return true;
            }

            if (ancestor is ArgumentSyntax argument && argument.Parent?.Parent is { } callSite)
            {
                var operation = model.GetOperation(callSite);
                switch (operation)
                {
                    case IInvocationOperation invocation:
                        if (HasSourceObservingParameters(invocation.TargetMethod, invocation.Arguments))
                        {
                            return true;
                        }
                        break;
                    case IObjectCreationOperation creation:
                        if (creation.Constructor is null || HasSourceObservingParameters(creation.Constructor, creation.Arguments))
                        {
                            return true;
                        }
                        break;
                    case IPropertyReferenceOperation indexer:
                        if (indexer.Property.Parameters.Any(HasSourceObservingAttribute) ||
                            indexer.Arguments.Any(a => a.Value is IInterpolatedStringHandlerCreationOperation))
                        {
                            return true;
                        }
                        break;
                    default:
                        // Dynamic calls, unrecognized call sites, or missing operations: retain conservatively.
                        return true;
                }
            }
        }

        return false;
    }

    private static bool HasSourceObservingParameters(IMethodSymbol method, System.Collections.Immutable.ImmutableArray<IArgumentOperation> arguments)
    {
        if (arguments.Any(a => a.Value is IInterpolatedStringHandlerCreationOperation))
        {
            return true;
        }
        foreach (var parameter in method.Parameters)
        {
            if (HasSourceObservingAttribute(parameter))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasSourceObservingAttribute(IParameterSymbol parameter)
    {
        foreach (var attribute in parameter.GetAttributes())
        {
            var name = attribute.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (name is "global::System.Runtime.CompilerServices.CallerArgumentExpressionAttribute" or
                "global::System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute")
            {
                return true;
            }
        }
        return false;
    }
}
