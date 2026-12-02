// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.TypeSpec.Generator;

/// <summary>Selects direct generic ordinary-method signature outer names, preserving arguments and executable uses.</summary>
internal static class MethodSignatureGenericTypeReductionRule
{
    internal static void CollectEdits(IReadOnlyList<MethodDeclarationSyntax> methods, SemanticModel model, GenericTypeNameReduction names, IDictionary<SyntaxNode, SyntaxNode> edits)
    {
        foreach (var method in methods)
        {
            if (method.Parent is not TypeDeclarationSyntax || method.ExplicitInterfaceSpecifier is not null ||
                model.GetDeclaredSymbol(method) is not IMethodSymbol { MethodKind: MethodKind.Ordinary } owner ||
                !owner.ExplicitInterfaceImplementations.IsEmpty || owner.Parameters.Length != method.ParameterList.Parameters.Count)
            {
                continue;
            }
            var ownerNamespace = owner.ContainingType.ContainingNamespace;
            // Return constraints are reported on the method name; do not veto unrelated parameter/body slots.
            if (names.TryShorten(method.ReturnType, [owner.ReturnType], ownerNamespace) is { } returnType &&
                (!GenericTypeNameReduction.HasErrorConstraint(owner.ReturnType) ||
                 !model.GetDiagnostics(TextSpan.FromBounds(method.ReturnType.SpanStart, method.Identifier.Span.End)).Any(d => d.Severity == DiagnosticSeverity.Error)))
            {
                edits.Add(method.ReturnType, returnType);
            }
            foreach (var parameter in method.ParameterList.Parameters)
            {
                // Parameter constraint errors likewise occur on the parameter name, outside its type span.
                if (parameter.Type is { } type && model.GetDeclaredSymbol(parameter) is IParameterSymbol declared &&
                    SymbolEqualityComparer.Default.Equals(declared.ContainingSymbol, owner) &&
                    declared.Ordinal < owner.Parameters.Length &&
                    SymbolEqualityComparer.Default.Equals(declared, owner.Parameters[declared.Ordinal]) &&
                    names.TryShorten(type, [declared.Type], ownerNamespace) is { } parameterType &&
                    (!GenericTypeNameReduction.HasErrorConstraint(declared.Type) ||
                     !model.GetDiagnostics(parameter.Span).Any(d => d.Severity == DiagnosticSeverity.Error)))
                {
                    edits.Add(type, parameterType);
                }
            }
        }
    }
}
