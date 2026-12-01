// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Preserves a direct field/property nullable wrapper while shortening its proved named element.</summary>
internal static class NullableDeclarationTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var nullable in root.DescendantNodes().OfType<NullableTypeSyntax>())
        {
            if (nullable.ElementType is not NameSyntax || nullable.ContainsAnnotations ||
                nullable.DescendantTrivia().Any(t => nullable.Span.Contains(t.Span)) ||
                model.GetTypeInfo(nullable).Type is not { } originalType ||
                model.GetTypeInfo(nullable.ElementType).Type is not INamedTypeSymbol leaf ||
                !IsSupportedShape(originalType, leaf))
            {
                continue;
            }
            var ownerNamespace = GetOwnerNamespace(nullable, originalType, model);
            if (ownerNamespace == null || names.TryShorten(nullable.ElementType, ownerNamespace) is not { } element)
            {
                continue;
            }
            var candidate = nullable.WithElementType(element);
            var bound = model.GetSpeculativeTypeInfo(nullable.SpanStart, candidate, SpeculativeBindingOption.BindAsTypeOrNamespace);
            // Roslyn 4.8 type-syntax queries omit the top-level annotation. The original
            // declaration contract is checked separately below; retain its literal '?' and context.
            if (SymbolEqualityComparer.IncludeNullability.Equals(originalType, bound.Type))
            {
                edits.Add(nullable, candidate);
            }
        }
    }

    private static bool IsSupportedShape(ITypeSymbol originalType, INamedTypeSymbol leaf)
    {
        if (leaf.TypeKind == TypeKind.Error || leaf.IsRefLikeType)
        {
            return false;
        }
        if (originalType.IsReferenceType)
        {
            return SymbolEqualityComparer.Default.Equals(originalType, leaf);
        }
        return leaf.IsValueType && originalType is INamedTypeSymbol named &&
            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            named.TypeArguments.Length == 1 && SymbolEqualityComparer.Default.Equals(named.TypeArguments[0], leaf);
    }

    private static INamespaceSymbol? GetOwnerNamespace(NullableTypeSyntax nullable, ITypeSymbol originalType, SemanticModel model)
    {
        if (nullable.Parent is VariableDeclarationSyntax { Parent: FieldDeclarationSyntax } variables &&
            ReferenceEquals(variables.Type, nullable) &&
            model.GetDeclaredSymbol(variables.Variables[0]) is IFieldSymbol field)
        {
            if (variables.Variables.Any(v => model.GetDeclaredSymbol(v) is not IFieldSymbol symbol ||
                !HasNullableContract(symbol.Type, originalType)))
            {
                return null;
            }
            return field.ContainingType.ContainingNamespace;
        }
        if (nullable.Parent is PropertyDeclarationSyntax { Parent: TypeDeclarationSyntax, ExplicitInterfaceSpecifier: null } property &&
            ReferenceEquals(property.Type, nullable) && model.GetDeclaredSymbol(property) is IPropertySymbol symbol &&
            HasNullableContract(symbol.Type, originalType))
        {
            return symbol.ContainingType.ContainingNamespace;
        }
        return null;
    }

    private static bool HasNullableContract(ITypeSymbol declaredType, ITypeSymbol syntaxType) =>
        declaredType.NullableAnnotation == NullableAnnotation.Annotated &&
        SymbolEqualityComparer.Default.Equals(declaredType, syntaxType);
}
