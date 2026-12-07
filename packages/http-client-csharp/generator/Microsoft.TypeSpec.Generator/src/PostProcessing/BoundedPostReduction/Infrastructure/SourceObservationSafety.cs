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
    private const string ExpressionDelegateTypeName = "global::System.Linq.Expressions.Expression<TDelegate>";
    private const string CallerArgumentExpressionAttributeName = "global::System.Runtime.CompilerServices.CallerArgumentExpressionAttribute";
    private const string InterpolatedStringHandlerArgumentAttributeName = "global::System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute";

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
                var isPotentialNameOf = inv.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" };
                var isMemberAccessReceiver = inv.Expression is MemberAccessExpressionSyntax extAccess &&
                    extAccess.Expression.Span.Contains(member.Span);
                if (isPotentialNameOf || isMemberAccessReceiver)
                {
                    var invOp = model.GetOperation(inv);
                    if (invOp is INameOfOperation)
                    {
                        return true;
                    }

                    if (isMemberAccessReceiver &&
                        invOp is IInvocationOperation invocation &&
                        invocation.TargetMethod.IsExtensionMethod &&
                        HasSourceObservingParameters(invocation.TargetMethod, invocation.Arguments))
                    {
                        return true;
                    }
                }
            }

            if (ancestor is AnonymousFunctionExpressionSyntax lambda &&
                model.GetTypeInfo(lambda).ConvertedType is INamedTypeSymbol converted &&
                converted.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
                ExpressionDelegateTypeName)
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
            if (name is CallerArgumentExpressionAttributeName or
                InterpolatedStringHandlerArgumentAttributeName)
            {
                return true;
            }
        }
        return false;
    }
}
