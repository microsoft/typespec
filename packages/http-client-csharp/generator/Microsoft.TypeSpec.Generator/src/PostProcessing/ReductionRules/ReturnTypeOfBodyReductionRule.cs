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
/// The adopted body-only source-observation slice: an independent default local,
/// followed by a direct private-helper call with typeof of the same named type.
/// This is not permission to change arbitrary expressions or captured subtrees.
/// </summary>
internal static class ReturnTypeOfBodyReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Parent is not ClassDeclarationSyntax || method.ExplicitInterfaceSpecifier != null ||
                method.Body is not { Statements.Count: 2 } body ||
                body.Statements[0] is not LocalDeclarationStatementSyntax local ||
                local.Modifiers.Count != 0 || local.AttributeLists.Count != 0 ||
                local.UsingKeyword != default || local.AwaitKeyword != default ||
                local.Declaration.Variables.Count != 1 ||
                local.Declaration.Variables[0].Initializer?.Value is not LiteralExpressionSyntax initializer ||
                !initializer.IsKind(SyntaxKind.DefaultLiteralExpression) ||
                body.Statements[1] is not ReturnStatementSyntax
                {
                    Expression: InvocationExpressionSyntax
                    {
                        Expression: IdentifierNameSyntax,
                        ArgumentList.Arguments.Count: 1
                    } invocationSyntax
                } ||
                invocationSyntax.ArgumentList.Arguments[0] is not { NameColon: null } argument ||
                argument.RefKindKeyword != default || argument.Expression is not TypeOfExpressionSyntax typeOfSyntax ||
                model.GetDeclaredSymbol(method) is not IMethodSymbol owner || owner.IsAsync || owner.Arity != 0 ||
                owner.ReturnType.SpecialType != SpecialType.System_Object || owner.ReturnsByRef || owner.ReturnsByRefReadonly ||
                owner.Parameters.Length != 1 || owner.Parameters[0].Type.SpecialType != SpecialType.System_Object ||
                owner.Parameters[0].RefKind != RefKind.None ||
                model.GetDeclaredSymbol(local.Declaration.Variables[0]) is not ILocalSymbol seed ||
                seed.IsConst || seed.RefKind != RefKind.None ||
                model.GetOperation(typeOfSyntax) is not ITypeOfOperation typeOf ||
                !SymbolEqualityComparer.Default.Equals(seed.Type, typeOf.TypeOperand) ||
                model.GetOperation(invocationSyntax) is not IInvocationOperation invocation)
            {
                continue;
            }

            var helper = invocation.TargetMethod;
            if (helper.MethodKind != MethodKind.Ordinary || helper.Arity != 0 ||
                helper.DeclaredAccessibility != Accessibility.Private || helper.ReducedFrom != null ||
                helper.IsExtensionMethod || helper.Parameters.Length == 0 ||
                helper.Parameters[0].Type.SpecialType != SpecialType.System_Object ||
                helper.Parameters[0].RefKind != RefKind.None || helper.Parameters[0].IsParams ||
                !SymbolEqualityComparer.Default.Equals(helper.ContainingType, owner.ContainingType) ||
                !invocation.Arguments.Any(a => a.ArgumentKind == ArgumentKind.Explicit && a.Parameter?.Ordinal == 0))
            {
                continue;
            }

            // The local is outside the returned argument's captured text. A prior
            // ordinary-local edit may already cover this exact node with a used import.
            if (!edits.ContainsKey(local.Declaration.Type) &&
                names.TryShorten(local.Declaration.Type, owner.ContainingType.ContainingNamespace,
                    allowUnusedNormalImport: true) is { } shortenedSeed)
            {
                edits.Add(local.Declaration.Type, shortenedSeed);
            }

            // Require an actual single required parameter and no observing/unknown
            // attributes. A CAE overload or any extra implicit argument retains typeof.
            // Direct return-call ownership excludes an enclosing captured argument.
            if (helper.Parameters.Length != 1 || helper.Parameters[0].IsOptional ||
                helper.Parameters[0].GetAttributes().Length != 0 || helper.GetAttributes().Length != 0 ||
                helper.GetReturnTypeAttributes().Length != 0 || helper.PartialDefinitionPart != null ||
                helper.PartialImplementationPart != null || helper.ReturnsByRef || helper.ReturnsByRefReadonly ||
                helper.ReturnType.SpecialType != SpecialType.System_Object || invocation.Arguments.Length != 1)
            {
                continue;
            }

            if (names.TryShorten(typeOfSyntax.Type, owner.ContainingType.ContainingNamespace,
                allowUnusedNormalImport: true) is { } shortenedOperand)
            {
                edits.Add(typeOfSyntax.Type, shortenedOperand);
            }
        }
    }
}
