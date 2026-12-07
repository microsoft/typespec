// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Shortens qualified scalar type names in XML documentation cref attributes
/// (e.g. <c>&lt;exception cref="global::System.ArgumentNullException"/&gt;</c> to <c>ArgumentNullException</c>,
/// <c>&lt;see cref="global::Example.Cat.Name"/&gt;</c> to <c>Cat.Name</c>)
/// using speculative cref semantic-model binding.
/// </summary>
internal static class XmlCrefTypeReductionRule
{
    internal static void CollectEdits(
        List<QualifiedCrefSyntax> candidates,
        SyntaxNode root,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var cref in candidates)
        {
            var crefInfo = model.GetSymbolInfo(cref);
            if (crefInfo.CandidateReason != CandidateReason.None || crefInfo.Symbol is not { } origCrefSymbol)
            {
                continue;
            }

            var anchor = GetNonTriviaAnchor(cref, root);

            // Case 1: cref="global::System.ArgumentNullException" (Container is namespace, Member is simple type name)
            if (origCrefSymbol is INamedTypeSymbol targetType &&
                targetType.TypeKind != TypeKind.Error && targetType.Arity == 0 && targetType.ContainingType == null &&
                cref.Member is NameMemberCrefSyntax { Name: IdentifierNameSyntax, Parameters: null } &&
                !cref.DescendantTrivia().Any(t => cref.Span.Contains(t.Span)))
            {
                if (!IsImportAndAliasSafe(anchor, targetType, model, imports))
                {
                    continue;
                }

                if (!SyntaxNodeBuckets.TryEscapeIdentifier(targetType.Name, out var escapedName))
                {
                    continue;
                }
                var candidateCref = SyntaxFactory.NameMemberCref(SyntaxFactory.IdentifierName(escapedName))
                    .WithTriviaFrom(cref);
                if (SpeculativeCrefMatches(model, cref.SpanStart, candidateCref, origCrefSymbol) && !edits.ContainsKey(cref))
                {
                    edits.Add(cref, candidateCref);
                }
                continue;
            }

            // Case 2: cref="global::Example.Cat.Name" (Container is qualified scalar type, no parameter list)
            if (cref.Member is not NameMemberCrefSyntax { Parameters: null })
            {
                continue;
            }
            var container = cref.Container;
            var isSimpleType = container is QualifiedNameSyntax { Right: IdentifierNameSyntax } or
                AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
            if (!isSimpleType || container.DescendantTrivia().Any(t => container.Span.Contains(t.Span)))
            {
                continue;
            }

            var containerInfo = model.GetSymbolInfo(container);
            if (containerInfo.CandidateReason != CandidateReason.None ||
                containerInfo.Symbol is not INamedTypeSymbol containerType ||
                containerType.TypeKind == TypeKind.Error || containerType.Arity != 0 || containerType.ContainingType != null)
            {
                continue;
            }

            if (!IsImportAndAliasSafe(anchor, containerType, model, imports))
            {
                continue;
            }

            if (!SyntaxNodeBuckets.TryEscapeIdentifier(containerType.Name, out var escapedContainerName))
            {
                continue;
            }
            var candidateContainer = SyntaxFactory.ParseName(escapedContainerName).WithTriviaFrom(container);
            var candidateQualified = cref.WithContainer(candidateContainer);
            if (SpeculativeCrefMatches(model, cref.SpanStart, candidateQualified, origCrefSymbol) && !edits.ContainsKey(container))
            {
                edits.Add(container, candidateContainer);
            }
        }
    }

    private static bool IsImportAndAliasSafe(
        SyntaxNode anchor,
        INamedTypeSymbol target,
        SemanticModel model,
        ExistingNamespaceImportSafety imports)
    {
        if (imports.HasAliasConflict(anchor, target.Name))
        {
            return false;
        }

        var enclosing = model.GetEnclosingSymbol(anchor.SpanStart);
        var ownerNamespace = enclosing is INamespaceSymbol ns ? ns : enclosing?.ContainingNamespace;
        if (ownerNamespace is null)
        {
            return false;
        }

        if (!SymbolEqualityComparer.Default.Equals(
            model.Compilation.GetCompilationNamespace(target.ContainingNamespace),
            model.Compilation.GetCompilationNamespace(ownerNamespace)))
        {
            if (!imports.HasUsedOrActivatableImport(anchor, target.ContainingNamespace))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SpeculativeCrefMatches(SemanticModel model, int position, CrefSyntax candidate, ISymbol original)
    {
        if (!model.TryGetSpeculativeSemanticModel(position, candidate, out var specModel) || specModel is null)
        {
            return false;
        }

        var specInfo = specModel.GetSymbolInfo(candidate);
        return specInfo.CandidateReason == CandidateReason.None &&
            SymbolEqualityComparer.Default.Equals(original, specInfo.Symbol);
    }

    private static SyntaxNode GetNonTriviaAnchor(SyntaxNode node, SyntaxNode root)
    {
        var current = node;
        while (current.Parent is not null)
        {
            current = current.Parent;
        }
        return current is StructuredTriviaSyntax structured && structured.ParentTrivia.Token.Parent is { } parent
            ? parent
            : root;
    }
}
