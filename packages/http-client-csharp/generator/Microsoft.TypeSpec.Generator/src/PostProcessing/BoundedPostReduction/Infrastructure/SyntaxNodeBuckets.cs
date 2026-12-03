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
    internal List<FieldDeclarationSyntax> Fields { get; } = [];
    internal List<PropertyDeclarationSyntax> Properties { get; } = [];
    internal List<MethodDeclarationSyntax> Methods { get; } = [];
    internal List<EventFieldDeclarationSyntax> EventFields { get; } = [];
    internal List<EventDeclarationSyntax> Events { get; } = [];
    internal List<ConstructorDeclarationSyntax> Constructors { get; } = [];
    internal List<DelegateDeclarationSyntax> Delegates { get; } = [];
    internal List<SimpleBaseTypeSyntax> BaseTypes { get; } = [];
    internal List<TypeParameterConstraintClauseSyntax> Constraints { get; } = [];
    internal List<OperatorDeclarationSyntax> Operators { get; } = [];
    internal List<ConversionOperatorDeclarationSyntax> Conversions { get; } = [];
    internal List<LocalDeclarationStatementSyntax> Locals { get; } = [];
    internal List<ArrayTypeSyntax> Arrays { get; } = [];
    internal List<NullableTypeSyntax> Nullables { get; } = [];
    internal List<MemberAccessExpressionSyntax> StaticMemberCandidates { get; } = [];
    internal List<ObjectCreationExpressionSyntax> ObjectCreationCandidates { get; } = [];
    internal List<TypeArgumentListSyntax> TypeArgumentLists { get; } = [];

    internal static SyntaxNodeBuckets Collect(SyntaxNode root, bool includeHybridExpressionCandidates)
    {
        var buckets = new SyntaxNodeBuckets();
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case FieldDeclarationSyntax field:
                    buckets.Fields.Add(field);
                    break;
                case PropertyDeclarationSyntax property:
                    buckets.Properties.Add(property);
                    break;
                case MethodDeclarationSyntax method:
                    buckets.Methods.Add(method);
                    break;
                case EventFieldDeclarationSyntax eventField:
                    buckets.EventFields.Add(eventField);
                    break;
                case EventDeclarationSyntax @event:
                    buckets.Events.Add(@event);
                    break;
                case ConstructorDeclarationSyntax ctor:
                    buckets.Constructors.Add(ctor);
                    break;
                case DelegateDeclarationSyntax del:
                    buckets.Delegates.Add(del);
                    break;
                case SimpleBaseTypeSyntax baseType:
                    buckets.BaseTypes.Add(baseType);
                    break;
                case TypeParameterConstraintClauseSyntax constraint:
                    buckets.Constraints.Add(constraint);
                    break;
                case OperatorDeclarationSyntax op:
                    buckets.Operators.Add(op);
                    break;
                case ConversionOperatorDeclarationSyntax conversion:
                    buckets.Conversions.Add(conversion);
                    break;
                case LocalDeclarationStatementSyntax local:
                    buckets.Locals.Add(local);
                    break;
                case ArrayTypeSyntax array:
                    buckets.Arrays.Add(array);
                    break;
                case NullableTypeSyntax nullable:
                    buckets.Nullables.Add(nullable);
                    break;
                case MemberAccessExpressionSyntax member when member.IsKind(SyntaxKind.SimpleMemberAccessExpression) && HasGlobalRoot(member.Expression):
                    buckets.StaticMemberCandidates.Add(member);
                    break;
                case ObjectCreationExpressionSyntax creation when includeHybridExpressionCandidates && HasGlobalRoot(creation.Type):
                    buckets.ObjectCreationCandidates.Add(creation);
                    break;
                case TypeArgumentListSyntax argList when includeHybridExpressionCandidates && HasAnyGlobalArgument(argList):
                    buckets.TypeArgumentLists.Add(argList);
                    break;
            }
        }
        return buckets;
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
}
