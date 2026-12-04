// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Reduces qualified scalar, constructed-generic, array, and nullable types in
/// <c>using</c> statements, <c>catch</c> declarations, <c>foreach</c> statements,
/// <c>out</c> variable declarations, local function signatures, and explicitly typed lambda parameters.
/// </summary>
internal static class StatementDeclarationReductionRule
{
    internal static void CollectEdits(
        SyntaxNodeBuckets buckets,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (buckets.UsingStatements is not null)
        {
            foreach (var usingStmt in buckets.UsingStatements)
            {
                if (usingStmt.Declaration is not null && !SourceObservationSafety.IsSourceObserved(usingStmt, model))
                {
                    LocalDeclarationReductionRule.CollectVariableDeclarationEdits(
                        usingStmt.Declaration, model, names, generics, edits);
                }
            }
        }

        if (buckets.CatchDeclarations is not null)
        {
            foreach (var catchDecl in buckets.CatchDeclarations)
            {
                CollectCatchDeclarationEdit(catchDecl, model, names, generics, edits);
            }
        }

        if (buckets.ForEachStatements is not null)
        {
            foreach (var forEachStmt in buckets.ForEachStatements)
            {
                CollectForEachEdit(forEachStmt, model, names, generics, edits);
            }
        }

        if (buckets.DeclarationExpressions is not null)
        {
            foreach (var declExpr in buckets.DeclarationExpressions)
            {
                CollectDeclarationExpressionEdit(declExpr, model, names, generics, edits);
            }
        }

        if (buckets.LocalFunctions is not null)
        {
            foreach (var localFunc in buckets.LocalFunctions)
            {
                CollectLocalFunctionEdits(localFunc, model, names, generics, edits);
            }
        }

        if (buckets.ParenthesizedLambdas is not null)
        {
            foreach (var lambda in buckets.ParenthesizedLambdas)
            {
                CollectLambdaParameterEdits(lambda, model, names, generics, edits);
            }
        }
    }

    private static void CollectCatchDeclarationEdit(
        CatchDeclarationSyntax catchDecl,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        var type = catchDecl.Type;
        if (edits.ContainsKey(type) || SourceObservationSafety.IsSourceObserved(catchDecl, model))
        {
            return;
        }

        if (model.GetTypeInfo(type).Type is not INamedTypeSymbol target || target.TypeKind == TypeKind.Error)
        {
            return;
        }

        if (!catchDecl.Identifier.IsKind(SyntaxKind.None))
        {
            if (model.GetDeclaredSymbol(catchDecl) is not ILocalSymbol localSymbol ||
                !SymbolEqualityComparer.Default.Equals(localSymbol.Type, target))
            {
                return;
            }
        }

        var ownerNamespace = LocalDeclarationReductionRule.GetEnclosingNamespace(model, catchDecl.SpanStart);
        if (ownerNamespace is null)
        {
            return;
        }

        if (names.TryShorten(type, ownerNamespace) is { } scalar)
        {
            edits.Add(type, scalar);
        }
        else if (generics.TryShorten(type, [target.WithNullableAnnotation(NullableAnnotation.NotAnnotated)], ownerNamespace, allowAnnotatedRefContract: true) is { } generic)
        {
            edits.Add(type, generic);
        }
    }

    private static void CollectForEachEdit(
        ForEachStatementSyntax forEachStmt,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        var type = forEachStmt.Type;
        if (type.IsVar || edits.ContainsKey(type) || !LocalDeclarationReductionRule.HasGlobalTypeTarget(type) ||
            SourceObservationSafety.IsSourceObserved(forEachStmt, model))
        {
            return;
        }

        if (model.GetDeclaredSymbol(forEachStmt) is not ILocalSymbol localSymbol)
        {
            return;
        }

        var info = model.GetForEachStatementInfo(forEachStmt);
        if (info.ElementType is null || info.ElementType.TypeKind == TypeKind.Error)
        {
            return;
        }

        var ownerNamespace = LocalDeclarationReductionRule.GetEnclosingNamespace(model, forEachStmt.SpanStart);
        if (ownerNamespace is null)
        {
            return;
        }

        CollectLocalTypedNode(type, localSymbol.Type, ownerNamespace, model, names, generics, edits);
    }

    private static void CollectDeclarationExpressionEdit(
        DeclarationExpressionSyntax declExpr,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        var type = declExpr.Type;
        if (type.IsVar || edits.ContainsKey(type) || !LocalDeclarationReductionRule.HasGlobalTypeTarget(type) ||
            SourceObservationSafety.IsSourceObserved(declExpr, model))
        {
            return;
        }

        ITypeSymbol? declaredType = declExpr.Designation switch
        {
            SingleVariableDesignationSyntax single when model.GetDeclaredSymbol(single) is ILocalSymbol local => local.Type,
            DiscardDesignationSyntax => model.GetTypeInfo(type).Type,
            _ => null
        };
        if (declaredType is null || declaredType.TypeKind == TypeKind.Error)
        {
            return;
        }

        var ownerNamespace = LocalDeclarationReductionRule.GetEnclosingNamespace(model, declExpr.SpanStart);
        if (ownerNamespace is null)
        {
            return;
        }

        CollectLocalTypedNode(type, declaredType, ownerNamespace, model, names, generics, edits);
    }

    private static void CollectLocalFunctionEdits(
        LocalFunctionStatementSyntax localFunc,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (SourceObservationSafety.IsSourceObserved(localFunc, model) ||
            model.GetDeclaredSymbol(localFunc) is not IMethodSymbol symbol)
        {
            return;
        }

        var ownerNamespace = symbol.ContainingNamespace;
        CollectSignatureTypedNode(localFunc.ReturnType, symbol.ReturnType, ownerNamespace, model, names, generics, edits);

        var parameters = localFunc.ParameterList.Parameters;
        for (var i = 0; i < parameters.Count && i < symbol.Parameters.Length; i++)
        {
            if (parameters[i].Type is { } paramType)
            {
                CollectSignatureTypedNode(paramType, symbol.Parameters[i].Type, ownerNamespace, model, names, generics, edits);
            }
        }
    }

    private static void CollectLambdaParameterEdits(
        ParenthesizedLambdaExpressionSyntax lambda,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (SourceObservationSafety.IsSourceObserved(lambda, model))
        {
            return;
        }

        if (model.GetTypeInfo(lambda).ConvertedType is INamedTypeSymbol converted &&
            converted.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
            "global::System.Linq.Expressions.Expression<TDelegate>")
        {
            return;
        }

        var ownerNamespace = LocalDeclarationReductionRule.GetEnclosingNamespace(model, lambda.SpanStart);
        if (ownerNamespace is null)
        {
            return;
        }

        foreach (var param in lambda.ParameterList.Parameters)
        {
            if (param.Type is not { } paramType || model.GetDeclaredSymbol(param) is not IParameterSymbol paramSymbol)
            {
                continue;
            }

            CollectSignatureTypedNode(paramType, paramSymbol.Type, ownerNamespace, model, names, generics, edits);
        }
    }

    private static void CollectLocalTypedNode(
        TypeSyntax type,
        ITypeSymbol declaredType,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (names.TryShorten(type, ownerNamespace) is { } scalar)
        {
            edits.Add(type, scalar);
        }
        else if (generics.TryShorten(type, [declaredType], ownerNamespace, allowAnnotatedRefContract: true) is { } generic)
        {
            edits.Add(type, generic);
        }
        else if (type is ArrayTypeSyntax array &&
            ConstructedTypeNameReduction.TryShortenLocalArray(array, [declaredType], ownerNamespace, model, names) is { } shortenedArray)
        {
            edits.Add(array, shortenedArray);
        }
        else if (type is NullableTypeSyntax nullable &&
            ConstructedTypeNameReduction.TryShortenLocalNullable(nullable, [declaredType], ownerNamespace, model, names) is { } shortenedNullable)
        {
            edits.Add(nullable, shortenedNullable);
        }
    }

    private static void CollectSignatureTypedNode(
        TypeSyntax type,
        ITypeSymbol declaredType,
        INamespaceSymbol ownerNamespace,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        GenericTypeNameReduction generics,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        if (edits.ContainsKey(type))
        {
            return;
        }

        if (names.TryShorten(type, ownerNamespace) is { } scalar)
        {
            edits.Add(type, scalar);
        }
        else if (generics.TryShorten(type, [declaredType], ownerNamespace) is { } generic)
        {
            edits.Add(type, generic);
        }
        else if (ConstructedTypeNameReduction.TryShortenSignatureWrapper(type, declaredType, ownerNamespace, model, names) is { } wrapper)
        {
            edits.Add(type, wrapper);
        }
    }
}
