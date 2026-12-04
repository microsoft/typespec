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
/// Reduces direct non-generic default-local and typeof operand names inside
/// non-source-observed two-statement <c>T seed = default; return PrivateHelper(typeof(T));</c>
/// member method bodies.
/// </summary>
internal static class ReturnTypeOfBodyReductionRule
{
    internal static void CollectEdits(
        IReadOnlyList<MethodDeclarationSyntax> nodes,
        SemanticModel model,
        QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var method in nodes)
        {
            if (!TryMatchCandidateBody(method, out var local, out var invocationSyntax, out var typeOfSyntax))
            {
                continue;
            }

            if (!TryBindCandidateSymbols(method, local, invocationSyntax, typeOfSyntax, model, out var owner, out var invocation))
            {
                continue;
            }

            var helper = invocation.TargetMethod;
            if (!IsSupportedHelperInvocation(helper, owner, invocation))
            {
                continue;
            }

            if (!edits.ContainsKey(local.Declaration.Type) &&
                names.TryShorten(local.Declaration.Type, owner.ContainingType.ContainingNamespace) is { } shortenedSeed)
            {
                edits.Add(local.Declaration.Type, shortenedSeed);
            }

            if (CanShortenTypeOfOperand(helper, invocation) &&
                names.TryShorten(typeOfSyntax.Type, owner.ContainingType.ContainingNamespace) is { } shortenedOperand)
            {
                edits.Add(typeOfSyntax.Type, shortenedOperand);
            }
        }
    }

    private static bool TryMatchCandidateBody(
        MethodDeclarationSyntax method,
        out LocalDeclarationStatementSyntax local,
        out InvocationExpressionSyntax invocationSyntax,
        out TypeOfExpressionSyntax typeOfSyntax)
    {
        local = null!;
        invocationSyntax = null!;
        typeOfSyntax = null!;

        if (method.Parent is not ClassDeclarationSyntax ||
            method.ExplicitInterfaceSpecifier != null ||
            method.Body is not { Statements.Count: 2 } body)
        {
            return false;
        }

        if (body.Statements[0] is not LocalDeclarationStatementSyntax candidateLocal ||
            candidateLocal.Modifiers.Count != 0 ||
            candidateLocal.AttributeLists.Count != 0 ||
            candidateLocal.UsingKeyword != default ||
            candidateLocal.AwaitKeyword != default ||
            candidateLocal.Declaration.Variables.Count != 1 ||
            candidateLocal.Declaration.Variables[0].Initializer?.Value is not LiteralExpressionSyntax initializer ||
            !initializer.IsKind(SyntaxKind.DefaultLiteralExpression))
        {
            return false;
        }

        if (body.Statements[1] is not ReturnStatementSyntax
            {
                Expression: InvocationExpressionSyntax
                {
                    Expression: IdentifierNameSyntax,
                    ArgumentList.Arguments.Count: 1
                } candidateInvocation
            })
        {
            return false;
        }

        var argument = candidateInvocation.ArgumentList.Arguments[0];
        if (argument.NameColon != null ||
            argument.RefKindKeyword != default ||
            argument.Expression is not TypeOfExpressionSyntax candidateTypeOf)
        {
            return false;
        }

        local = candidateLocal;
        invocationSyntax = candidateInvocation;
        typeOfSyntax = candidateTypeOf;
        return true;
    }

    private static bool TryBindCandidateSymbols(
        MethodDeclarationSyntax method,
        LocalDeclarationStatementSyntax local,
        InvocationExpressionSyntax invocationSyntax,
        TypeOfExpressionSyntax typeOfSyntax,
        SemanticModel model,
        out IMethodSymbol owner,
        out IInvocationOperation invocation)
    {
        owner = null!;
        invocation = null!;

        if (model.GetDeclaredSymbol(method) is not IMethodSymbol candidateOwner ||
            candidateOwner.IsAsync ||
            candidateOwner.Arity != 0 ||
            candidateOwner.ReturnType.SpecialType != SpecialType.System_Object ||
            candidateOwner.ReturnsByRef ||
            candidateOwner.ReturnsByRefReadonly ||
            candidateOwner.Parameters.Length != 1 ||
            candidateOwner.Parameters[0].Type.SpecialType != SpecialType.System_Object ||
            candidateOwner.Parameters[0].RefKind != RefKind.None)
        {
            return false;
        }

        if (model.GetDeclaredSymbol(local.Declaration.Variables[0]) is not ILocalSymbol seed ||
            seed.IsConst ||
            seed.RefKind != RefKind.None)
        {
            return false;
        }

        if (model.GetOperation(typeOfSyntax) is not ITypeOfOperation typeOf ||
            !SymbolEqualityComparer.Default.Equals(seed.Type, typeOf.TypeOperand))
        {
            return false;
        }

        if (model.GetOperation(invocationSyntax) is not IInvocationOperation candidateInvocation)
        {
            return false;
        }

        owner = candidateOwner;
        invocation = candidateInvocation;
        return true;
    }

    private static bool IsSupportedHelperInvocation(IMethodSymbol helper, IMethodSymbol owner, IInvocationOperation invocation)
    {
        if (helper.MethodKind != MethodKind.Ordinary ||
            helper.Arity != 0 ||
            helper.DeclaredAccessibility != Accessibility.Private ||
            helper.ReducedFrom != null ||
            helper.IsExtensionMethod ||
            !SymbolEqualityComparer.Default.Equals(helper.ContainingType, owner.ContainingType))
        {
            return false;
        }

        if (helper.Parameters.Length == 0 ||
            helper.Parameters[0].Type.SpecialType != SpecialType.System_Object ||
            helper.Parameters[0].RefKind != RefKind.None ||
            helper.Parameters[0].IsParams)
        {
            return false;
        }

        return invocation.Arguments.Any(a => a.ArgumentKind == ArgumentKind.Explicit && a.Parameter?.Ordinal == 0);
    }

    private static bool CanShortenTypeOfOperand(IMethodSymbol helper, IInvocationOperation invocation)
    {
        return helper.Parameters.Length == 1 &&
            !helper.Parameters[0].IsOptional &&
            helper.Parameters[0].GetAttributes().Length == 0 &&
            helper.GetAttributes().Length == 0 &&
            helper.GetReturnTypeAttributes().Length == 0 &&
            helper.PartialDefinitionPart == null &&
            helper.PartialImplementationPart == null &&
            !helper.ReturnsByRef &&
            !helper.ReturnsByRefReadonly &&
            helper.ReturnType.SpecialType == SpecialType.System_Object &&
            invocation.Arguments.Length == 1;
    }
}
