// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Collects all rule-relevant syntax nodes in a single tree walk so BoundedPostReducer
/// avoids redundant root.DescendantNodes() traversals per document.
/// </summary>
internal sealed class SyntaxNodeBuckets
{
    internal List<FieldDeclarationSyntax>? Fields { get; private set; }
    internal List<PropertyDeclarationSyntax>? Properties { get; private set; }
    internal List<MethodDeclarationSyntax>? Methods { get; private set; }
    internal List<EventFieldDeclarationSyntax>? EventFields { get; private set; }
    internal List<EventDeclarationSyntax>? Events { get; private set; }
    internal List<ConstructorDeclarationSyntax>? Constructors { get; private set; }
    internal List<DelegateDeclarationSyntax>? Delegates { get; private set; }
    internal List<SimpleBaseTypeSyntax>? BaseTypes { get; private set; }
    internal List<TypeParameterConstraintClauseSyntax>? Constraints { get; private set; }
    internal List<OperatorDeclarationSyntax>? Operators { get; private set; }
    internal List<ConversionOperatorDeclarationSyntax>? Conversions { get; private set; }
    internal List<LocalDeclarationStatementSyntax>? Locals { get; private set; }
    internal List<ArrayTypeSyntax>? Arrays { get; private set; }
    internal List<NullableTypeSyntax>? Nullables { get; private set; }
    internal List<MemberAccessExpressionSyntax>? StaticMemberCandidates { get; private set; }
    internal List<ObjectCreationExpressionSyntax>? ObjectCreationCandidates { get; private set; }
    internal List<TypeArgumentListSyntax>? TypeArgumentLists { get; private set; }
    internal List<QualifiedCrefSyntax>? QualifiedCrefCandidates { get; private set; }
    internal List<UsingStatementSyntax>? UsingStatements { get; private set; }
    internal List<CatchDeclarationSyntax>? CatchDeclarations { get; private set; }
    internal List<ForEachStatementSyntax>? ForEachStatements { get; private set; }
    internal List<DeclarationExpressionSyntax>? DeclarationExpressions { get; private set; }
    internal List<LocalFunctionStatementSyntax>? LocalFunctions { get; private set; }
    internal List<ParenthesizedLambdaExpressionSyntax>? ParenthesizedLambdas { get; private set; }

    internal static SyntaxNodeBuckets Collect(SyntaxNode root)
    {
        var buckets = new SyntaxNodeBuckets();
        foreach (var node in root.DescendantNodes(
            static n => n is not DirectiveTriviaSyntax,
            descendIntoTrivia: root.HasStructuredTrivia))
        {
            if (node is QualifiedCrefSyntax cref)
            {
                if (HasGlobalRoot(cref.Container) &&
                    !cref.ContainsAnnotations &&
                    !HasCrefAncestor(cref))
                {
                    (buckets.QualifiedCrefCandidates ??= []).Add(cref);
                }
                continue;
            }

            if (node.IsStructuredTrivia || node.IsPartOfStructuredTrivia())
            {
                continue;
            }

            switch (node)
            {
                case FieldDeclarationSyntax field:
                    (buckets.Fields ??= []).Add(field);
                    break;
                case PropertyDeclarationSyntax property:
                    (buckets.Properties ??= []).Add(property);
                    break;
                case MethodDeclarationSyntax method:
                    (buckets.Methods ??= []).Add(method);
                    break;
                case EventFieldDeclarationSyntax eventField:
                    (buckets.EventFields ??= []).Add(eventField);
                    break;
                case EventDeclarationSyntax @event:
                    (buckets.Events ??= []).Add(@event);
                    break;
                case ConstructorDeclarationSyntax ctor:
                    (buckets.Constructors ??= []).Add(ctor);
                    break;
                case DelegateDeclarationSyntax del:
                    (buckets.Delegates ??= []).Add(del);
                    break;
                case SimpleBaseTypeSyntax baseType:
                    (buckets.BaseTypes ??= []).Add(baseType);
                    break;
                case TypeParameterConstraintClauseSyntax constraint:
                    (buckets.Constraints ??= []).Add(constraint);
                    break;
                case OperatorDeclarationSyntax op:
                    (buckets.Operators ??= []).Add(op);
                    break;
                case ConversionOperatorDeclarationSyntax conversion:
                    (buckets.Conversions ??= []).Add(conversion);
                    break;
                case LocalDeclarationStatementSyntax local:
                    (buckets.Locals ??= []).Add(local);
                    break;
                case ArrayTypeSyntax array:
                    (buckets.Arrays ??= []).Add(array);
                    break;
                case NullableTypeSyntax nullable:
                    (buckets.Nullables ??= []).Add(nullable);
                    break;
                case MemberAccessExpressionSyntax member when member.IsKind(SyntaxKind.SimpleMemberAccessExpression) && HasGlobalRoot(member.Expression):
                    (buckets.StaticMemberCandidates ??= []).Add(member);
                    break;
                case ObjectCreationExpressionSyntax creation when HasGlobalRoot(creation.Type):
                    (buckets.ObjectCreationCandidates ??= []).Add(creation);
                    break;
                case TypeArgumentListSyntax argList when HasAnyGlobalArgument(argList):
                    (buckets.TypeArgumentLists ??= []).Add(argList);
                    break;
                case UsingStatementSyntax usingStmt when usingStmt.Declaration is not null:
                    (buckets.UsingStatements ??= []).Add(usingStmt);
                    break;
                case CatchDeclarationSyntax catchDecl when HasGlobalRoot(catchDecl.Type):
                    (buckets.CatchDeclarations ??= []).Add(catchDecl);
                    break;
                case ForEachStatementSyntax forEachStmt:
                    (buckets.ForEachStatements ??= []).Add(forEachStmt);
                    break;
                case DeclarationExpressionSyntax declExpr:
                    (buckets.DeclarationExpressions ??= []).Add(declExpr);
                    break;
                case LocalFunctionStatementSyntax localFunc:
                    (buckets.LocalFunctions ??= []).Add(localFunc);
                    break;
                case ParenthesizedLambdaExpressionSyntax lambda when HasAnyTypedParameter(lambda.ParameterList):
                    (buckets.ParenthesizedLambdas ??= []).Add(lambda);
                    break;
            }
        }
        return buckets;
    }

    private static bool HasCrefAncestor(SyntaxNode node)
    {
        for (var current = node.Parent; current != null; current = current.Parent)
        {
            if (current is CrefSyntax)
            {
                return true;
            }
        }
        return false;
    }

    internal static bool HasGlobalRoot(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax member => HasGlobalRoot(member.Expression),
        QualifiedNameSyntax qualified => HasGlobalRoot(qualified.Left),
        AliasQualifiedNameSyntax alias => alias.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword),
        _ => false
    };

    internal static string EscapeIdentifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ||
        SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
            ? "@" + name
            : name;

    private static bool HasAnyGlobalArgument(TypeArgumentListSyntax argList)
    {
        foreach (var arg in argList.Arguments)
        {
            if (HasGlobalRoot(arg))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasAnyTypedParameter(ParameterListSyntax parameterList)
    {
        foreach (var param in parameterList.Parameters)
        {
            if (param.Type is not null)
            {
                return true;
            }
        }
        return false;
    }
}
