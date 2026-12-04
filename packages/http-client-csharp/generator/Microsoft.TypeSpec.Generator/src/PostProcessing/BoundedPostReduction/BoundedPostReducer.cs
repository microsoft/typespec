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
    internal static SyntaxNode Reduce(SyntaxNode root, SemanticModel model) =>
        ReduceWithSkipCheck(root, model, out _);

    internal static SyntaxNode ReduceWithSkipCheck(SyntaxNode root, SemanticModel model, out bool needsRoslynSimplification)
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
            needsRoslynSimplification = true;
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
        var reducedRoot = edits.Count == 0
            ? root
            : root.ReplaceNodes(edits.Keys, (original, rewritten) => ApplyEdit(original, rewritten, edits[original]));

        needsRoslynSimplification = NeedsRoslynSimplification(root, model, imports, edits, reducedRoot);
        return reducedRoot;
    }

    /// <summary>
    /// Conservative syntax-only check for whether Roslyn's <c>Simplifier.ReduceAsync</c> could
    /// still simplify any construct in <paramref name="root"/>. Returns <c>false</c> only when
    /// no simplifier-relevant syntax remains, allowing fallback to be skipped safely.
    /// </summary>
    internal static bool NeedsRoslynSimplification(SyntaxNode root) =>
        HasSyntaxOnlySimplifierTriggers(root, checkMemberAccessAndNullable: true);

    private static bool NeedsRoslynSimplification(
        SyntaxNode originalRoot,
        SemanticModel model,
        ExistingNamespaceImportSafety imports,
        Dictionary<SyntaxNode, SyntaxNode> edits,
        SyntaxNode reducedRoot)
    {
        if (HasSyntaxOnlySimplifierTriggers(reducedRoot, checkMemberAccessAndNullable: false))
        {
            return true;
        }

        var hasStaticOrUnsupportedUsings = !imports.HasNoAliasesOrExternsInCompilation;
        foreach (var node in originalRoot.DescendantNodes(
            descendIntoChildren: n => !(edits.TryGetValue(n, out var replacement) && replacement is IdentifierNameSyntax),
            descendIntoTrivia: false))
        {
            switch (node)
            {
                case NullableTypeSyntax nullable:
                    if ((model.GetNullableContext(nullable.SpanStart) & NullableContext.AnnotationsEnabled) == 0 &&
                        model.GetTypeInfo(nullable.ElementType).Type is not { IsValueType: true })
                    {
                        return true;
                    }
                    break;

                case MemberAccessExpressionSyntax member when !edits.ContainsKey(member):
                    if (MemberAccessNeedsRoslyn(member, model, hasStaticOrUnsupportedUsings))
                    {
                        return true;
                    }
                    break;
            }
        }

        return false;
    }

    private static bool MemberAccessNeedsRoslyn(
        MemberAccessExpressionSyntax member,
        SemanticModel model,
        bool hasStaticOrUnsupportedUsings)
    {
        if (!member.IsKind(SyntaxKind.SimpleMemberAccessExpression))
        {
            return false;
        }

        var receiver = member.Expression;
        var symbol = model.GetSymbolInfo(receiver).Symbol;
        switch (symbol)
        {
            case INamedTypeSymbol receiverType:
                if (hasStaticOrUnsupportedUsings ||
                    receiverType.TypeKind == TypeKind.Error ||
                    receiverType.Arity != 0 ||
                    receiverType.ContainingType != null)
                {
                    return true;
                }

                var enclosingSymbol = model.GetEnclosingSymbol(member.SpanStart);
                var enclosingType = enclosingSymbol as INamedTypeSymbol ?? enclosingSymbol?.ContainingType;
                return IsEnclosingOrBaseType(receiverType, enclosingType);

            case ILocalSymbol or IParameterSymbol or IPropertySymbol or IFieldSymbol or IMethodSymbol or IEventSymbol or IRangeVariableSymbol or IDiscardSymbol:
                return false;

            case null when receiver is ObjectCreationExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax or LiteralExpressionSyntax or ConditionalAccessExpressionSyntax:
                return model.GetTypeInfo(receiver).Type is not { TypeKind: not TypeKind.Error };

            default:
                // Namespace receiver, error, dynamic, or unrecognized symbol: retain conservatively.
                return true;
        }
    }

    private static bool IsEnclosingOrBaseType(INamedTypeSymbol receiverType, INamedTypeSymbol? enclosingType)
    {
        for (var current = enclosingType; current != null; current = current.ContainingType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, receiverType))
            {
                return true;
            }

            for (var baseType = current.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(baseType, receiverType))
                {
                    return true;
                }
            }

            foreach (var iface in current.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(iface, receiverType))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasSyntaxOnlySimplifierTriggers(SyntaxNode root, bool checkMemberAccessAndNullable)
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
                case ThisExpressionSyntax:
                case BaseExpressionSyntax:
                case ParenthesizedExpressionSyntax:
                case ParenthesizedPatternSyntax:
                case CastExpressionSyntax:
                case DefaultExpressionSyntax:
                case QualifiedCrefSyntax:
                case AnonymousObjectMemberDeclaratorSyntax { NameEquals: not null }:
                case TupleElementSyntax { Identifier.RawKind: not 0 }:
                case ArgumentSyntax { NameColon: not null, Parent: TupleExpressionSyntax }:
                case ParameterSyntax { Type: not null, Parent.Parent: ParenthesizedLambdaExpressionSyntax }:
                case UsingDirectiveSyntax { Alias: not null }:
                    return true;
                case MemberAccessExpressionSyntax when checkMemberAccessAndNullable:
                case NullableTypeSyntax when checkMemberAccessAndNullable:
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
            if (token.IsKind(SyntaxKind.IdentifierToken) &&
                token.Text.StartsWith("@", StringComparison.Ordinal) &&
                SyntaxFacts.GetKeywordKind(token.ValueText) == SyntaxKind.None)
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
