// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Shortens qualified attribute names (preserving Roslyn's <c>Attribute</c> suffix stripping)
/// and bounded attribute-argument references (<c>typeof(T)</c> and static/enum member receivers)
/// using speculative attribute semantic-model verification.
/// </summary>
internal static class AttributeReductionRule
{
    private const string AttributeSuffix = "Attribute";

    internal static void CollectEdits(
        IReadOnlyList<AttributeSyntax> attributes,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var attribute in attributes)
        {
            var attrInfo = model.GetSymbolInfo(attribute);
            if (attrInfo.CandidateReason != CandidateReason.None ||
                attrInfo.Symbol is not IMethodSymbol origCtor ||
                origCtor.ContainingType is not INamedTypeSymbol attrType ||
                attrType.TypeKind == TypeKind.Error)
            {
                continue;
            }

            var enclosing = model.GetEnclosingSymbol(attribute.SpanStart);
            var ownerNamespace = enclosing is INamespaceSymbol ns ? ns : enclosing?.ContainingNamespace;
            if (ownerNamespace is null)
            {
                continue;
            }

            if (SyntaxNodeBuckets.HasGlobalRoot(attribute.Name) &&
                !edits.ContainsKey(attribute.Name) &&
                !attribute.Name.ContainsAnnotations)
            {
                if (TryShortenAttributeName(attribute, attrType, origCtor, ownerNamespace, model, imports) is { } shortenedName)
                {
                    edits.Add(attribute.Name, shortenedName);
                }
            }

            if (attribute.ArgumentList is not null && !HasSourceObservingParameters(origCtor))
            {
                CollectAttributeArgumentEdits(attribute, origCtor, ownerNamespace, model, imports, names, edits);
            }
        }
    }

    private static NameSyntax? TryShortenAttributeName(
        AttributeSyntax attribute,
        INamedTypeSymbol target,
        IMethodSymbol origCtor,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        ExistingNamespaceImportSafety imports)
    {
        if (target.ContainingType != null || target.IsUnboundGenericType)
        {
            return null;
        }

        if (!SymbolEqualityComparer.Default.Equals(
            model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
            model.Compilation.GetCompilationNamespace(ownerNamespace)) &&
            !imports.HasUsedOrActivatableImport(attribute.Name, target.ContainingNamespace))
        {
            return null;
        }

        var hasStrippableSuffix = target.Name.EndsWith(AttributeSuffix, StringComparison.Ordinal) &&
            target.Name.Length > AttributeSuffix.Length;
        var strippedName = hasStrippableSuffix ? target.Name[..^AttributeSuffix.Length] : null;

        if (target.Arity == 0)
        {
            var isSimple = attribute.Name is QualifiedNameSyntax { Right: IdentifierNameSyntax } or
                AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
            if (!isSimple || attribute.Name.DescendantTrivia().Any(t => attribute.Name.Span.Contains(t.Span)))
            {
                return null;
            }

            if (strippedName is not null && !imports.HasAliasConflict(attribute.Name, strippedName))
            {
                var candidate = SyntaxFactory.IdentifierName(SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(strippedName)))
                    .WithTriviaFrom(attribute.Name);
                if (SpeculativeAttributeMatches(model, attribute, attribute.WithName(candidate), origCtor))
                {
                    return candidate;
                }
            }

            if (!imports.HasAliasConflict(attribute.Name, target.Name))
            {
                var candidate = SyntaxFactory.IdentifierName(SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(target.Name)))
                    .WithTriviaFrom(attribute.Name);
                if (SpeculativeAttributeMatches(model, attribute, attribute.WithName(candidate), origCtor))
                {
                    return candidate;
                }
            }

            return null;
        }

        var terminal = attribute.Name switch
        {
            QualifiedNameSyntax { Right: GenericNameSyntax generic } => generic,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax generic } => generic,
            _ => null
        };
        if (terminal is null || !GenericTypeNameReduction.ValidType(target) ||
            attribute.Name.DescendantTrivia().Any(t => attribute.Name.Span.Contains(t.Span) &&
                !(terminal.TypeArgumentList.FullSpan.Contains(t.Span) &&
                    (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))) ||
            GenericTypeNameReduction.HasErrorConstraint(target) &&
            model.GetDiagnostics(attribute.Span).Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        if (strippedName is not null && !imports.HasAliasConflict(attribute.Name, strippedName))
        {
            var candidate = terminal.WithIdentifier(SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(strippedName)))
                .WithTriviaFrom(attribute.Name);
            if (SpeculativeAttributeMatches(model, attribute, attribute.WithName(candidate), origCtor))
            {
                return candidate;
            }
        }

        if (!imports.HasAliasConflict(attribute.Name, target.Name))
        {
            var candidate = terminal.WithTriviaFrom(attribute.Name);
            if (SpeculativeAttributeMatches(model, attribute, attribute.WithName(candidate), origCtor))
            {
                return candidate;
            }
        }

        return null;
    }

    private static void CollectAttributeArgumentEdits(
        AttributeSyntax attribute,
        IMethodSymbol origCtor,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var arg in attribute.ArgumentList!.Arguments)
        {
            foreach (var node in arg.Expression.DescendantNodesAndSelf())
            {
                if (node is TypeOfExpressionSyntax typeOf &&
                    SyntaxNodeBuckets.HasGlobalRoot(typeOf.Type) &&
                    !edits.ContainsKey(typeOf.Type) &&
                    !typeOf.Type.ContainsAnnotations)
                {
                    if (model.GetOperation(typeOf) is not ITypeOfOperation origTypeOf ||
                        origTypeOf.TypeOperand is not INamedTypeSymbol typeTarget ||
                        typeTarget.TypeKind == TypeKind.Error || typeTarget.ContainingType != null ||
                        typeTarget.Arity != 0)
                    {
                        continue;
                    }

                    var shortened = names.TryShorten(typeOf.Type, ownerNamespace);
                    if (shortened is null)
                    {
                        continue;
                    }

                    var annotation = new SyntaxAnnotation();
                    var candidateAttr = attribute.ReplaceNode(typeOf.Type, shortened.WithAdditionalAnnotations(annotation));
                    if (model.TryGetSpeculativeSemanticModel(attribute.SpanStart, candidateAttr, out var specModel) &&
                        specModel is not null &&
                        specModel.GetSymbolInfo(candidateAttr) is { CandidateReason: CandidateReason.None, Symbol: IMethodSymbol specCtor } &&
                        SymbolEqualityComparer.IncludeNullability.Equals(origCtor, specCtor))
                    {
                        var changedType = candidateAttr.GetAnnotatedNodes(annotation).OfType<TypeSyntax>().SingleOrDefault();
                        if (changedType?.Parent is TypeOfExpressionSyntax changedTypeOf &&
                            specModel.GetOperation(changedTypeOf) is ITypeOfOperation specTypeOf &&
                            SymbolEqualityComparer.IncludeNullability.Equals(origTypeOf.TypeOperand, specTypeOf.TypeOperand))
                        {
                            edits.Add(typeOf.Type, shortened);
                        }
                    }
                }
                else if (node is MemberAccessExpressionSyntax member &&
                    member.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                    SyntaxNodeBuckets.HasGlobalRoot(member.Expression) &&
                    !edits.ContainsKey(member.Expression) &&
                    !member.Expression.ContainsAnnotations)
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
                        receiverType.TypeKind == TypeKind.Error || receiverType.Arity != 0 || receiverType.ContainingType != null)
                    {
                        continue;
                    }

                    var memberInfo = model.GetSymbolInfo(member);
                    if (memberInfo.CandidateReason != CandidateReason.None ||
                        memberInfo.Symbol is not IFieldSymbol { IsStatic: true } origField)
                    {
                        continue;
                    }

                    if (imports.HasAliasConflict(receiver, receiverType.Name))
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

                    var candidateReceiver = SyntaxFactory.IdentifierName(SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(receiverType.Name)))
                        .WithTriviaFrom(receiver);
                    var annotation = new SyntaxAnnotation();
                    var candidateAttr = attribute.ReplaceNode(receiver, candidateReceiver.WithAdditionalAnnotations(annotation));
                    if (model.TryGetSpeculativeSemanticModel(attribute.SpanStart, candidateAttr, out var specModel) &&
                        specModel is not null &&
                        specModel.GetSymbolInfo(candidateAttr) is { CandidateReason: CandidateReason.None, Symbol: IMethodSymbol specCtor } &&
                        SymbolEqualityComparer.IncludeNullability.Equals(origCtor, specCtor))
                    {
                        var changedReceiver = candidateAttr.GetAnnotatedNodes(annotation).SingleOrDefault();
                        if (changedReceiver?.Parent is MemberAccessExpressionSyntax changedMember &&
                            specModel.GetSymbolInfo(changedMember) is { CandidateReason: CandidateReason.None, Symbol: IFieldSymbol specField } &&
                            SymbolEqualityComparer.IncludeNullability.Equals(origField, specField))
                        {
                            edits.Add(receiver, candidateReceiver);
                        }
                    }
                }
            }
        }
    }

    private static bool SpeculativeAttributeMatches(
        SemanticModel model,
        AttributeSyntax original,
        AttributeSyntax candidate,
        IMethodSymbol origCtor)
    {
        if (!model.TryGetSpeculativeSemanticModel(original.SpanStart, candidate, out var specModel) || specModel is null)
        {
            return false;
        }

        var specInfo = specModel.GetSymbolInfo(candidate);
        return specInfo.CandidateReason == CandidateReason.None &&
            SymbolEqualityComparer.IncludeNullability.Equals(origCtor, specInfo.Symbol);
    }

    private static bool HasSourceObservingParameters(IMethodSymbol ctor)
    {
        foreach (var param in ctor.Parameters)
        {
            foreach (var attr in param.GetAttributes())
            {
                var name = attr.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (name is "global::System.Runtime.CompilerServices.CallerArgumentExpressionAttribute" or
                    "global::System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute")
                {
                    return true;
                }
            }
        }
        return false;
    }
}
