// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct array/nullable slots of named delegate invoke signatures.</summary>
internal static class DelegateSignatureConstructedTypeReductionRule
{
    internal static void CollectEdits(SyntaxNode root, SemanticModel model, QualifiedTypeNameReduction names,
        IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var declaration in root.DescendantNodes().OfType<DelegateDeclarationSyntax>())
        {
            if (declaration.Parent is not (CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax) ||
                model.GetDeclaredSymbol(declaration) is not INamedTypeSymbol
                    { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: not null } owner)
            {
                continue;
            }
            var invoke = owner.DelegateInvokeMethod;
            if (SignatureWrapperTypeNameReduction.TryShorten(declaration.ReturnType, invoke.ReturnType,
                owner.ContainingNamespace, model, names) is { } returnType)
            {
                edits.Add(declaration.ReturnType, returnType);
            }
            foreach (var parameter in declaration.ParameterList.Parameters)
            {
                if (parameter.Type is { } type && model.GetDeclaredSymbol(parameter) is IParameterSymbol declared &&
                    declared.Ordinal < invoke.Parameters.Length &&
                    SymbolEqualityComparer.Default.Equals(declared, invoke.Parameters[declared.Ordinal]) &&
                    SignatureWrapperTypeNameReduction.TryShorten(type, invoke.Parameters[declared.Ordinal].Type,
                        owner.ContainingNamespace, model, names) is { } shortened)
                {
                    edits.Add(type, shortened);
                }
            }
        }
    }
}
