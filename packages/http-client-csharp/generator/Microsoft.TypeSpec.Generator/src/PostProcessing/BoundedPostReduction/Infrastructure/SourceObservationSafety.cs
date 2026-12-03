// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Detects expression contexts whose exact source spelling can be observed at runtime
/// (expression trees, nameof, CallerArgumentExpression, InterpolatedStringHandlerArgument).
/// </summary>
internal static class SourceObservationSafety
{
    internal static bool IsSourceObserved(SyntaxNode member, SemanticModel model)
    {
        foreach (var ancestor in member.Ancestors())
        {
            if (ancestor is AttributeArgumentSyntax or AttributeSyntax)
            {
                return true;
            }

            if (ancestor is InterpolatedStringExpressionSyntax interpolated &&
                (model.GetOperation(interpolated) is IInterpolatedStringHandlerCreationOperation ||
                 model.GetTypeInfo(interpolated).ConvertedType?.SpecialType != SpecialType.System_String))
            {
                return true;
            }

            if (ancestor is ConditionalAccessExpressionSyntax cond && cond.Expression.Span.Contains(member.Span))
            {
                foreach (var condInv in cond.WhenNotNull.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
                {
                    if (model.GetOperation(condInv) is IInvocationOperation condOp &&
                        condOp.TargetMethod.IsExtensionMethod &&
                        HasSourceObservingParameters(condOp.TargetMethod, condOp.Arguments))
                    {
                        return true;
                    }
                }
            }

            if (ancestor is InvocationExpressionSyntax inv)
            {
                var invOp = model.GetOperation(inv);
                if (invOp is INameOfOperation)
                {
                    return true;
                }

                if (invOp is IInvocationOperation invocation &&
                    invocation.TargetMethod.IsExtensionMethod &&
                    inv.Expression is MemberAccessExpressionSyntax extAccess &&
                    extAccess.Expression.Span.Contains(member.Span) &&
                    HasSourceObservingParameters(invocation.TargetMethod, invocation.Arguments))
                {
                    return true;
                }
            }

            if (ancestor is AnonymousFunctionExpressionSyntax lambda &&
                model.GetTypeInfo(lambda).ConvertedType is INamedTypeSymbol converted &&
                converted.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
                "global::System.Linq.Expressions.Expression<TDelegate>")
            {
                return true;
            }

            if (ancestor is ArgumentSyntax argument && argument.Parent?.Parent is { } callSite)
            {
                var operation = model.GetOperation(callSite);
                switch (operation)
                {
                    case IInvocationOperation invocation:
                        if (HasSourceObservingParameters(invocation.TargetMethod, invocation.Arguments))
                        {
                            return true;
                        }
                        break;
                    case IObjectCreationOperation creation:
                        if (creation.Constructor is null || HasSourceObservingParameters(creation.Constructor, creation.Arguments))
                        {
                            return true;
                        }
                        break;
                    case IPropertyReferenceOperation indexer:
                        if (indexer.Property.Parameters.Any(HasSourceObservingAttribute) ||
                            indexer.Arguments.Any(a => a.Value is IInterpolatedStringHandlerCreationOperation))
                        {
                            return true;
                        }
                        break;
                    default:
                        // Dynamic calls, unrecognized call sites, or missing operations: retain conservatively.
                        return true;
                }
            }
        }

        return false;
    }

    private static bool HasSourceObservingParameters(IMethodSymbol method, ImmutableArray<IArgumentOperation> arguments)
    {
        if (arguments.Any(a => a.Value is IInterpolatedStringHandlerCreationOperation))
        {
            return true;
        }
        foreach (var parameter in method.Parameters)
        {
            if (HasSourceObservingAttribute(parameter))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasSourceObservingAttribute(IParameterSymbol parameter)
    {
        foreach (var attribute in parameter.GetAttributes())
        {
            var name = attribute.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (name is "global::System.Runtime.CompilerServices.CallerArgumentExpressionAttribute" or
                "global::System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute")
            {
                return true;
            }
        }
        return false;
    }
}
