// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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
        if (root.ContainsDirectives || root.ContainsDiagnostics ||
            root.SyntaxTree.Options is not CSharpParseOptions { Kind: SourceCodeKind.Regular } ||
            model.Compilation.Options.OutputKind != OutputKind.DynamicallyLinkedLibrary)
        {
            return root;
        }

        var names = new QualifiedTypeNameReduction(root, model);
        var edits = new Dictionary<SyntaxNode, SyntaxNode>();
        FieldTypeReductionRule.CollectEdits(root, model, names, edits);
        GenericDeclarationTypeReductionRule.CollectEdits(root, model, edits);
        PropertyTypeReductionRule.CollectEdits(root, model, names, edits);
        MethodSignatureTypeReductionRule.CollectEdits(root, model, names, edits);
        MethodSignatureConstructedTypeReductionRule.CollectEdits(root, model, names, edits);
        EventTypeReductionRule.CollectEdits(root, model, names, edits);
        NullableEventTypeReductionRule.CollectEdits(root, model, names, edits);
        ConstructorParameterTypeReductionRule.CollectEdits(root, model, names, edits);
        ConstructorParameterConstructedTypeReductionRule.CollectEdits(root, model, names, edits);
        DelegateSignatureTypeReductionRule.CollectEdits(root, model, names, edits);
        DelegateSignatureConstructedTypeReductionRule.CollectEdits(root, model, names, edits);
        BaseTypeReductionRule.CollectEdits(root, model, names, edits);
        TypeConstraintReductionRule.CollectEdits(root, model, names, edits);
        OperatorSignatureTypeReductionRule.CollectEdits(root, model, names, edits);
        OperatorSignatureConstructedTypeReductionRule.CollectEdits(root, model, names, edits);
        LocalDeclarationTypeReductionRule.CollectEdits(root, model, names, edits);
        LocalDeclarationConstructedTypeReductionRule.CollectEdits(root, model, names, edits);
        ReturnTypeOfBodyReductionRule.CollectEdits(root, model, names, edits);
        ArrayDeclarationTypeReductionRule.CollectEdits(root, model, names, edits);
        NullableDeclarationTypeReductionRule.CollectEdits(root, model, names, edits);
        // Every decision uses the original snapshot; install the batch only once.
        return root.ReplaceNodes(edits.Keys, (original, _) => edits[original]);
    }
}
