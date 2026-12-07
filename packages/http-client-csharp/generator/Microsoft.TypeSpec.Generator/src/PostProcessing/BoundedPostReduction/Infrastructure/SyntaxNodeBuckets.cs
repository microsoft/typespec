// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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
                case ArrayTypeSyntax array when HasGlobalRoot(array.ElementType) && !array.IsPartOfStructuredTrivia():
                    (buckets.Arrays ??= []).Add(array);
                    break;
                case NullableTypeSyntax nullable when HasGlobalRoot(nullable.ElementType) && !nullable.IsPartOfStructuredTrivia():
                    (buckets.Nullables ??= []).Add(nullable);
                    break;
                case MemberAccessExpressionSyntax member when member.IsKind(SyntaxKind.SimpleMemberAccessExpression) && HasGlobalRoot(member.Expression) && !member.IsPartOfStructuredTrivia():
                    (buckets.StaticMemberCandidates ??= []).Add(member);
                    break;
                case ObjectCreationExpressionSyntax creation when HasGlobalRoot(creation.Type) && !creation.IsPartOfStructuredTrivia():
                    (buckets.ObjectCreationCandidates ??= []).Add(creation);
                    break;
                case TypeArgumentListSyntax argList when HasAnyGlobalArgument(argList) && !argList.IsPartOfStructuredTrivia():
                    (buckets.TypeArgumentLists ??= []).Add(argList);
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

    internal static bool HasGlobalTypeTarget(TypeSyntax type) => type switch
    {
        ArrayTypeSyntax array => HasGlobalRoot(array.ElementType),
        NullableTypeSyntax nullable => HasGlobalRoot(nullable.ElementType),
        _ => HasGlobalRoot(type)
    };

    internal static bool TryEscapeIdentifier(string name, [NotNullWhen(true)] out string? escaped)
    {
        if (SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None)
        {
            escaped = null;
            return false;
        }

        escaped = SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
            ? "@" + name
            : name;
        return true;
    }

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
