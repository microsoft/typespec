// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Shortens qualified scalar, generic, parameterized-member, and namespace XML documentation
/// <c>cref</c> attributes using speculative cref semantic-model binding.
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
            if (edits.ContainsKey(cref))
            {
                continue;
            }

            var crefInfo = model.GetSymbolInfo(cref);
            if (crefInfo.CandidateReason != CandidateReason.None || crefInfo.Symbol is not { } origCrefSymbol)
            {
                continue;
            }

            var anchor = GetNonTriviaAnchor(cref, root);

            // Case 1: cref="global::System.ArgumentNullException" or cref="global::System.Collections.Generic.IList{T}"
            if (origCrefSymbol is INamedTypeSymbol targetType &&
                targetType.TypeKind != TypeKind.Error && targetType.ContainingType == null &&
                cref.Member is NameMemberCrefSyntax { Parameters: null } memberCref)
            {
                if (targetType.Arity == 0 && memberCref.Name is IdentifierNameSyntax &&
                    !cref.DescendantTrivia().Any(t => cref.Span.Contains(t.Span)))
                {
                    if (!IsImportAndAliasSafe(anchor, targetType, model, imports))
                    {
                        continue;
                    }

                    var candidateCref = SyntaxFactory.NameMemberCref(
                        SyntaxFactory.IdentifierName(SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(targetType.Name))))
                        .WithTriviaFrom(cref);
                    if (SpeculativeCrefMatches(model, cref.SpanStart, candidateCref, origCrefSymbol))
                    {
                        edits.Add(cref, candidateCref);
                    }
                    continue;
                }

                if (targetType.Arity > 0 && memberCref.Name is GenericNameSyntax genericName &&
                    !HasDisallowedGenericTrivia(cref, genericName))
                {
                    if (!IsImportAndAliasSafe(anchor, targetType, model, imports))
                    {
                        continue;
                    }

                    var candidateGeneric = TryShortenCrefTypeArguments(genericName, anchor, model, imports);
                    var candidateCref = SyntaxFactory.NameMemberCref(candidateGeneric).WithTriviaFrom(cref);
                    if (SpeculativeCrefMatches(model, cref.SpanStart, candidateCref, origCrefSymbol))
                    {
                        edits.Add(cref, candidateCref);
                    }
                    continue;
                }
            }

            // Case 2: Namespace cref, e.g. cref="global::Example.Sub" -> cref="Sub"
            if (origCrefSymbol is INamespaceSymbol targetNs && !targetNs.IsGlobalNamespace &&
                cref.Member is NameMemberCrefSyntax { Name: IdentifierNameSyntax, Parameters: null } &&
                !cref.DescendantTrivia().Any(t => cref.Span.Contains(t.Span)) &&
                !imports.HasAliasConflict(anchor, targetNs.Name))
            {
                var candidateCref = SyntaxFactory.NameMemberCref(
                    SyntaxFactory.IdentifierName(SyntaxFactory.ParseToken(SyntaxNodeBuckets.EscapeIdentifier(targetNs.Name))))
                    .WithTriviaFrom(cref);
                if (SpeculativeCrefMatches(model, cref.SpanStart, candidateCref, origCrefSymbol))
                {
                    edits.Add(cref, candidateCref);
                }
                continue;
            }

            // Case 3: Member cref on scalar or generic container (with or without parameters),
            // e.g. cref="global::Example.Cat.Name", cref="global::Example.Cat.Feed(global::Example.Food)",
            // or cref="global::Example.Box{T}.Put(T)".
            if (cref.Member is not NameMemberCrefSyntax memberWithContainer)
            {
                continue;
            }

            var container = cref.Container;
            var containerInfo = model.GetSymbolInfo(container);
            if (containerInfo.CandidateReason != CandidateReason.None ||
                containerInfo.Symbol is not INamedTypeSymbol containerType ||
                containerType.TypeKind == TypeKind.Error || containerType.ContainingType != null)
            {
                continue;
            }

            if (!IsImportAndAliasSafe(anchor, containerType, model, imports))
            {
                continue;
            }

            TypeSyntax? candidateContainer = null;
            if (containerType.Arity == 0)
            {
                var isSimpleType = container is QualifiedNameSyntax { Right: IdentifierNameSyntax } or
                    AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
                if (isSimpleType && !container.DescendantTrivia().Any(t => container.Span.Contains(t.Span)))
                {
                    candidateContainer = SyntaxFactory.ParseName(SyntaxNodeBuckets.EscapeIdentifier(containerType.Name))
                        .WithTriviaFrom(container);
                }
            }
            else
            {
                var terminal = container switch
                {
                    QualifiedNameSyntax { Right: GenericNameSyntax g } => g,
                    AliasQualifiedNameSyntax { Name: GenericNameSyntax g } => g,
                    _ => null
                };
                if (terminal is not null && !HasDisallowedGenericTrivia(container, terminal))
                {
                    candidateContainer = TryShortenCrefTypeArguments(terminal, anchor, model, imports)
                        .WithTriviaFrom(container);
                }
            }

            if (candidateContainer is null)
            {
                continue;
            }

            if (!CanSafelyRewriteParameterizedMember(memberWithContainer, origCrefSymbol))
            {
                continue;
            }

            if (!TryShortenCrefParameters(memberWithContainer, anchor, model, imports, out var candidateMember))
            {
                continue;
            }

            var candidateQualified = cref.WithContainer(candidateContainer).WithMember(candidateMember);
            if (SpeculativeCrefMatches(model, cref.SpanStart, candidateQualified, origCrefSymbol))
            {
                edits.Add(cref, candidateQualified);
            }
        }
    }

    private static bool CanSafelyRewriteParameterizedMember(NameMemberCrefSyntax member, ISymbol origCrefSymbol)
    {
        if (member.Parameters is null)
        {
            return true;
        }

        if (origCrefSymbol is IMethodSymbol method && method.Parameters.Length == member.Parameters.Parameters.Count)
        {
            // Native Roslyn rewrites parameterized crefs from metadata and may add '?' to
            // nullable reference parameters; leave such crefs to Roslyn so '?' is preserved.
            for (var i = 0; i < method.Parameters.Length; i++)
            {
                if (method.Parameters[i].Type.NullableAnnotation == NullableAnnotation.Annotated &&
                    member.Parameters.Parameters[i].Type is not NullableTypeSyntax)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static GenericNameSyntax TryShortenCrefTypeArguments(
        GenericNameSyntax genericName,
        SyntaxNode anchor,
        SemanticModel model,
        ExistingNamespaceImportSafety imports)
    {
        var args = genericName.TypeArgumentList.Arguments;
        SeparatedSyntaxList<TypeSyntax>? updatedArgs = null;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!SyntaxNodeBuckets.HasGlobalRoot(arg) || arg.ContainsAnnotations)
            {
                continue;
            }

            if (TryShortenScalarCrefType(arg, anchor, model, imports) is { } shortened)
            {
                updatedArgs ??= args;
                updatedArgs = updatedArgs.Value.Replace(updatedArgs.Value[i], shortened);
            }
        }

        return updatedArgs.HasValue
            ? genericName.WithTypeArgumentList(genericName.TypeArgumentList.WithArguments(updatedArgs.Value))
            : genericName;
    }

    private static bool TryShortenCrefParameters(
        NameMemberCrefSyntax member,
        SyntaxNode anchor,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        out NameMemberCrefSyntax result)
    {
        result = member;
        if (member.Parameters is null)
        {
            return true;
        }

        var parameters = member.Parameters.Parameters;
        SeparatedSyntaxList<CrefParameterSyntax>? updated = null;
        for (var i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            if (!SyntaxNodeBuckets.HasGlobalRoot(param.Type))
            {
                if (param.Type.DescendantNodes().OfType<AliasQualifiedNameSyntax>()
                    .Any(a => a.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword)))
                {
                    // Leave parameterized cref to Roslyn if a wrapped parameter (e.g. T? or T[]) still has global::.
                    return false;
                }
                continue;
            }

            if (param.Type.ContainsAnnotations ||
                TryShortenScalarCrefType(param.Type, anchor, model, imports) is not { } shortened)
            {
                // Leave parameterized cref to Roslyn if any qualified parameter cannot be shortened,
                // because shortening only the container can prevent Roslyn's cref reducer from running.
                return false;
            }

            updated ??= parameters;
            updated = updated.Value.Replace(updated.Value[i], param.WithType(shortened));
        }

        result = updated.HasValue
            ? member.WithParameters(member.Parameters.WithParameters(updated.Value))
            : member;
        return true;
    }

    private static TypeSyntax? TryShortenScalarCrefType(
        TypeSyntax original,
        SyntaxNode anchor,
        SemanticModel model,
        ExistingNamespaceImportSafety imports)
    {
        var isSimple = original is QualifiedNameSyntax { Right: IdentifierNameSyntax } or
            AliasQualifiedNameSyntax { Name: IdentifierNameSyntax };
        if (!isSimple || original.DescendantTrivia().Any(t => original.Span.Contains(t.Span)))
        {
            return null;
        }

        if (model.GetTypeInfo(original).Type is not INamedTypeSymbol target ||
            target.TypeKind == TypeKind.Error || target.Arity != 0 || target.ContainingType != null ||
            !IsImportAndAliasSafe(anchor, target, model, imports))
        {
            return null;
        }

        return SyntaxFactory.ParseName(SyntaxNodeBuckets.EscapeIdentifier(target.Name))
            .WithTriviaFrom(original);
    }

    private static bool HasDisallowedGenericTrivia(SyntaxNode outer, GenericNameSyntax generic) =>
        outer.DescendantTrivia().Any(t => outer.Span.Contains(t.Span) &&
            !(generic.TypeArgumentList.FullSpan.Contains(t.Span) &&
                (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia))));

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
