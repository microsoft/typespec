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
    internal static SyntaxNode Reduce(SyntaxNode root, SemanticModel model, bool allowUnusedNormalImports = false)
    {
        if (!ReferenceEquals(root.SyntaxTree, model.SyntaxTree))
        {
            throw new ArgumentException("The syntax root and semantic model must belong to the same tree.");
        }
        if (HasUnsupportedDirectives(root, allowConditionalDirectives: allowUnusedNormalImports) || root.ContainsDiagnostics ||
            root.SyntaxTree.Options is not CSharpParseOptions { Kind: SourceCodeKind.Regular } ||
            model.Compilation.Options.OutputKind != OutputKind.DynamicallyLinkedLibrary)
        {
            return root;
        }

        var buckets = SyntaxNodeBuckets.Collect(root, includeHybridExpressionCandidates: allowUnusedNormalImports);
        var imports = new ExistingNamespaceImportSafety(root, model, allowCrossDocumentNonGlobalAliases: allowUnusedNormalImports);
        var names = new QualifiedTypeNameReduction(root, model, imports, allowUnusedNormalImports);
        var generics = new GenericTypeNameReduction(root, model, imports, allowUnusedNormalImports);
        var edits = new Dictionary<SyntaxNode, SyntaxNode>();
        if (buckets.Fields.Count > 0)
        {
            FieldTypeReductionRule.CollectEdits(buckets.Fields, model, names, edits);
        }
        if (buckets.Fields.Count > 0 || buckets.Properties.Count > 0)
        {
            GenericDeclarationTypeReductionRule.CollectEdits(buckets.Fields, buckets.Properties, model, generics, edits);
        }
        if (buckets.Properties.Count > 0)
        {
            PropertyTypeReductionRule.CollectEdits(buckets.Properties, model, names, edits);
        }
        if (buckets.Methods.Count > 0)
        {
            MethodSignatureTypeReductionRule.CollectEdits(buckets.Methods, model, names, edits);
            MethodSignatureGenericTypeReductionRule.CollectEdits(buckets.Methods, model, generics, edits);
            MethodSignatureConstructedTypeReductionRule.CollectEdits(buckets.Methods, model, names, edits);
        }
        if (buckets.EventFields.Count > 0 || buckets.Events.Count > 0)
        {
            EventTypeReductionRule.CollectEdits(buckets.EventFields, buckets.Events, model, names, edits);
            NullableEventTypeReductionRule.CollectEdits(buckets.EventFields, buckets.Events, model, names, edits);
        }
        if (buckets.Constructors.Count > 0)
        {
            ConstructorParameterTypeReductionRule.CollectEdits(buckets.Constructors, model, names, edits);
            ConstructorParameterConstructedTypeReductionRule.CollectEdits(buckets.Constructors, model, names, edits);
        }
        if (buckets.Delegates.Count > 0)
        {
            DelegateSignatureTypeReductionRule.CollectEdits(buckets.Delegates, model, names, edits);
            DelegateSignatureConstructedTypeReductionRule.CollectEdits(buckets.Delegates, model, names, edits);
        }
        if (buckets.BaseTypes.Count > 0)
        {
            BaseTypeReductionRule.CollectEdits(buckets.BaseTypes, model, names, edits);
        }
        if (buckets.Constraints.Count > 0)
        {
            TypeConstraintReductionRule.CollectEdits(buckets.Constraints, model, names, edits);
        }
        if (buckets.Operators.Count > 0 || buckets.Conversions.Count > 0)
        {
            OperatorSignatureTypeReductionRule.CollectEdits(buckets.Operators, buckets.Conversions, model, names, edits);
            OperatorSignatureConstructedTypeReductionRule.CollectEdits(buckets.Operators, buckets.Conversions, model, names, edits);
        }
        if (buckets.Locals.Count > 0)
        {
            LocalDeclarationTypeReductionRule.CollectEdits(buckets.Locals, model, names, edits);
            LocalDeclarationConstructedTypeReductionRule.CollectEdits(buckets.Locals, model, names, edits);
        }
        if (buckets.Methods.Count > 0)
        {
            ReturnTypeOfBodyReductionRule.CollectEdits(buckets.Methods, model, names, edits);
        }
        if (buckets.StaticMemberCandidates.Count > 0)
        {
            StaticMemberReceiverReductionRule.CollectEdits(root, buckets.StaticMemberCandidates, model, imports, edits);
        }
        if (allowUnusedNormalImports)
        {
            if (buckets.ObjectCreationCandidates.Count > 0)
            {
                ObjectCreationTypeReductionRule.CollectEdits(root, buckets.ObjectCreationCandidates, model, imports, allowUnusedNormalImports, edits);
            }
            if (buckets.TypeArgumentLists.Count > 0)
            {
                GenericTypeArgumentReductionRule.CollectEdits(buckets.TypeArgumentLists, model, names, generics, edits);
            }
            if (root.HasStructuredTrivia)
            {
                XmlCrefTypeReductionRule.CollectEdits(root, model, imports, edits);
            }
        }
        if (buckets.Arrays.Count > 0)
        {
            ArrayDeclarationTypeReductionRule.CollectEdits(buckets.Arrays, model, names, edits);
        }
        if (buckets.Nullables.Count > 0)
        {
            NullableDeclarationTypeReductionRule.CollectEdits(buckets.Nullables, model, names, edits);
        }
        // Every decision uses the original snapshot; install the batch only once.
        // Preserve bottom-up descendant edits (e.g. generic type arguments) when an
        // enclosing outer generic name is also shortened in the same batch.
        return edits.Count == 0
            ? root
            : root.ReplaceNodes(edits.Keys, (original, rewritten) => ApplyEdit(original, rewritten, edits[original]));
    }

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

    private static bool HasUnsupportedDirectives(SyntaxNode root, bool allowConditionalDirectives)
    {
        if (!root.ContainsDirectives)
        {
            return false;
        }

        return root.DescendantTrivia(descendIntoTrivia: true)
            .Where(t => t.IsDirective)
            .Any(t => !IsAllowedDirective(t.GetStructure(), allowConditionalDirectives));
    }

    private static bool IsAllowedDirective(SyntaxNode? structure, bool allowConditionalDirectives) => structure switch
    {
        NullableDirectiveTriviaSyntax nullable =>
            nullable.SettingToken.IsKind(SyntaxKind.DisableKeyword) &&
            nullable.TargetToken.IsKind(SyntaxKind.None),
        PragmaWarningDirectiveTriviaSyntax pragma =>
            pragma.ErrorCodes.Count > 0 &&
            !pragma.ErrorCodes.Any(IsUnusedImportCode),
        IfDirectiveTriviaSyntax or ElifDirectiveTriviaSyntax or ElseDirectiveTriviaSyntax or EndIfDirectiveTriviaSyntax =>
            allowConditionalDirectives,
        _ => false
    };

    private static bool IsUnusedImportCode(ExpressionSyntax code)
    {
        var text = code.ToString().Trim();
        return text.Equals("CS8019", StringComparison.OrdinalIgnoreCase) ||
            int.TryParse(text, out var number) && number == 8019;
    }
}
