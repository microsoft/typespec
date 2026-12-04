// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Coordinates bounded post-writing rules. Unsupported forms keep their spelling;
/// this is not a general simplifier or a complete replacement for its reductions.
/// </summary>
internal static class BoundedPostReducer
{
    internal static SyntaxNode Reduce(SyntaxNode root, SemanticModel model)
    {
        if (!ReferenceEquals(root.SyntaxTree, model.SyntaxTree))
        {
            throw new ArgumentException("The syntax root and semantic model must belong to the same tree.");
        }
        if (HasUnsupportedDirectives(root) || root.ContainsDiagnostics ||
            root.SyntaxTree.Options is not CSharpParseOptions { Kind: SourceCodeKind.Regular } ||
            model.Compilation.Options.OutputKind != OutputKind.DynamicallyLinkedLibrary ||
            ExistingNamespaceImportSafety.HasApplicableUsingAlias(root, model.Compilation))
        {
            return root;
        }

        var buckets = SyntaxNodeBuckets.Collect(root);
        var imports = new ExistingNamespaceImportSafety(root, model);
        var names = new QualifiedTypeNameReduction(model, imports);
        var generics = new GenericTypeNameReduction(model, imports);
        var edits = new Dictionary<SyntaxNode, SyntaxNode>();

        if (buckets.Fields is not null || buckets.Properties is not null || buckets.Arrays is not null || buckets.Nullables is not null)
        {
            DeclarationTypeReductionRule.CollectEdits(buckets, model, names, generics, edits);
        }
        if (buckets.Methods is not null)
        {
            MethodSignatureReductionRule.CollectEdits(buckets.Methods, model, names, generics, edits);
        }
        if (buckets.EventFields is not null || buckets.Events is not null)
        {
            EventTypeReductionRule.CollectEdits(buckets.EventFields, buckets.Events, model, names, edits);
        }
        if (buckets.Constructors is not null)
        {
            ConstructorSignatureReductionRule.CollectEdits(buckets.Constructors, model, names, edits);
        }
        if (buckets.Delegates is not null)
        {
            DelegateSignatureReductionRule.CollectEdits(buckets.Delegates, model, names, edits);
        }
        if (buckets.BaseTypes is not null || buckets.Constraints is not null)
        {
            InheritanceTypeReductionRule.CollectEdits(buckets.BaseTypes, buckets.Constraints, model, names, edits);
        }
        if (buckets.Operators is not null || buckets.Conversions is not null)
        {
            OperatorSignatureReductionRule.CollectEdits(buckets.Operators, buckets.Conversions, model, names, edits);
        }
        if (buckets.Locals is not null)
        {
            LocalDeclarationReductionRule.CollectEdits(buckets.Locals, model, names, edits);
        }
        if (buckets.Methods is not null)
        {
            ReturnTypeOfBodyReductionRule.CollectEdits(buckets.Methods, model, names, edits);
        }
        if (buckets.StaticMemberCandidates is not null)
        {
            StaticMemberReceiverReductionRule.CollectEdits(buckets.StaticMemberCandidates, model, imports, edits);
        }
        if (buckets.ObjectCreationCandidates is not null)
        {
            ObjectCreationTypeReductionRule.CollectEdits(buckets.ObjectCreationCandidates, model, imports, edits);
        }
        if (buckets.TypeOfExpressions is not null || buckets.DefaultExpressions is not null || buckets.ArrayCreations is not null)
        {
            TypeOfDefaultArrayReductionRule.CollectEdits(
                buckets.TypeOfExpressions,
                buckets.DefaultExpressions,
                buckets.ArrayCreations,
                model,
                imports,
                names,
                edits);
        }
        if (buckets.TypeArgumentLists is not null)
        {
            GenericTypeArgumentReductionRule.CollectEdits(buckets.TypeArgumentLists, model, names, generics, edits);
        }
        if (buckets.QualifiedCrefCandidates is not null)
        {
            XmlCrefTypeReductionRule.CollectEdits(buckets.QualifiedCrefCandidates, root, model, imports, edits);
        }

        // Every decision uses the original snapshot; install the batch only once.
        // Preserve bottom-up descendant edits (e.g. generic type arguments) when an
        // enclosing outer generic name is also shortened in the same batch.
        return edits.Count == 0
            ? root
            : root.ReplaceNodes(edits.Keys, (original, rewritten) => ApplyEdit(original, rewritten, edits[original]));
    }

    /// <summary>
    /// Conservative syntax-only check for whether Roslyn's <c>Simplifier.ReduceAsync</c> could
    /// still simplify any construct in <paramref name="root"/>. Returns <c>false</c> only when
    /// no simplifier-relevant syntax remains, allowing fallback to be skipped safely.
    /// </summary>
    internal static bool NeedsRoslynSimplification(SyntaxNode root)
    {
        if (root.ContainsDiagnostics)
        {
            return true;
        }

        foreach (var node in root.DescendantNodes(descendIntoTrivia: root.HasStructuredTrivia))
        {
            switch (node)
            {
                case AliasQualifiedNameSyntax:
                case MemberAccessExpressionSyntax:
                case ThisExpressionSyntax:
                case BaseExpressionSyntax:
                case ParenthesizedExpressionSyntax:
                case ParenthesizedPatternSyntax:
                case CastExpressionSyntax:
                case DefaultExpressionSyntax:
                case QualifiedCrefSyntax:
                case NullableTypeSyntax:
                case AnonymousObjectMemberDeclaratorSyntax { NameEquals: not null }:
                case TupleElementSyntax { Identifier.RawKind: not 0 }:
                case ArgumentSyntax { NameColon: not null, Parent: TupleExpressionSyntax }:
                case ParameterSyntax { Type: not null, Parent.Parent: ParenthesizedLambdaExpressionSyntax }:
                case UsingDirectiveSyntax { Alias: not null }:
                    return true;
                case QualifiedNameSyntax qualified when !IsUsingOrNamespaceDeclarationName(qualified):
                    return true;
                case AttributeSyntax attribute when attribute.Name is not IdentifierNameSyntax attrId ||
                    attrId.Identifier.ValueText.EndsWith("Attribute", StringComparison.Ordinal):
                    return true;
                case GenericNameSyntax generic when generic.Identifier.ValueText == "Nullable" ||
                    !SyntaxFacts.IsInTypeOnlyContext(generic):
                    return true;
                case IdentifierNameSyntax id when IsFrameworkTypeAliasName(id.Identifier.ValueText):
                    return true;
                case TypeCrefSyntax:
                    return true;
            }
        }

        foreach (var token in root.DescendantTokens(descendIntoTrivia: root.HasStructuredTrivia))
        {
            if (token.IsKind(SyntaxKind.IdentifierToken) && token.Text.StartsWith("@", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUsingOrNamespaceDeclarationName(QualifiedNameSyntax qualified)
    {
        SyntaxNode? current = qualified;
        while (current?.Parent is QualifiedNameSyntax parentQualified)
        {
            current = parentQualified;
        }
        return current?.Parent is UsingDirectiveSyntax or BaseNamespaceDeclarationSyntax;
    }

    private static bool IsFrameworkTypeAliasName(string name) => name is
        "Boolean" or "Byte" or "SByte" or "Int16" or "UInt16" or "Int32" or "UInt32" or
        "Int64" or "UInt64" or "Single" or "Double" or "Decimal" or "Char" or "String" or
        "Object" or "Void" or "IntPtr" or "UIntPtr" or "Nullable";

    private static SyntaxNode ApplyEdit(SyntaxNode original, SyntaxNode rewritten, SyntaxNode replacement)
    {
        if (!ReferenceEquals(original, rewritten) && replacement is GenericNameSyntax)
        {
            var terminal = rewritten switch
            {
                QualifiedNameSyntax { Right: GenericNameSyntax generic } => generic,
                AliasQualifiedNameSyntax { Name: GenericNameSyntax generic } => generic,
                _ => null
            };
            if (terminal is not null)
            {
                return terminal.WithTriviaFrom(rewritten);
            }
        }
        return replacement;
    }

    private static bool HasUnsupportedDirectives(SyntaxNode root)
    {
        if (!root.ContainsDirectives)
        {
            return false;
        }

        return root.DescendantTrivia(descendIntoTrivia: true)
            .Where(t => t.IsDirective)
            .Any(t => !IsAllowedDirective(t.GetStructure()));
    }

    private static bool IsAllowedDirective(SyntaxNode? structure) => structure switch
    {
        NullableDirectiveTriviaSyntax nullable =>
            nullable.SettingToken.IsKind(SyntaxKind.DisableKeyword) &&
            nullable.TargetToken.IsKind(SyntaxKind.None),
        PragmaWarningDirectiveTriviaSyntax pragma =>
            pragma.ErrorCodes.Count > 0 &&
            !pragma.ErrorCodes.Any(IsUnusedImportCode),
        IfDirectiveTriviaSyntax or ElifDirectiveTriviaSyntax or ElseDirectiveTriviaSyntax or EndIfDirectiveTriviaSyntax =>
            true,
        _ => false
    };

    private static bool IsUnusedImportCode(ExpressionSyntax code) => code switch
    {
        IdentifierNameSyntax identifier =>
            identifier.Identifier.ValueText.Equals(ExistingNamespaceImportSafety.UnusedImportDiagnosticId, StringComparison.OrdinalIgnoreCase),
        LiteralExpressionSyntax { Token.Value: int number } => number == 8019,
        _ => false
    };
}
