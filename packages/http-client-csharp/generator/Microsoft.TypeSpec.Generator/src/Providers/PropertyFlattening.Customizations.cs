// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.SourceInput;

namespace Microsoft.TypeSpec.Generator.Providers
{
    internal static partial class PropertyFlattening
    {
        private static readonly ConditionalWeakTable<NamedTypeSymbolProvider, Lazy<CustomOwnerSource>> CustomOwnerSources = new();

        private static bool IsCustomOwnerSupported(ModelProvider model, PropertyProvider[] properties, bool readOnlyProjections)
        {
            if (model.CustomCodeView is not { } customOwner || HasOnlyStaticPropertyHelpers(customOwner))
            {
                return true;
            }
            // Alias bodies bind generated storage names. Renamed custom wrappers
            // remain nested until their bindings can be rewritten safely.
            if (HasOnlyMappedAutoProperties(model, customOwner) && customOwner.Properties.All(property => properties.Any(generated =>
                generated.Name == property.Name && generated.InputProperty is { } source &&
                (source.Name == property.OriginalName || source.Name.ToIdentifierName() == property.OriginalName))))
            {
                return true;
            }
            if (readOnlyProjections)
            {
                return true;
            }
            if (customOwner is NamedTypeSymbolProvider namedOwner && GetCustomOwnerSource(namedOwner).HasOnlyDefaultDelegatingConstructor)
            {
                return true;
            }
            return model.InputModel.Properties.Any(property => property.Flatten) &&
                customOwner is NamedTypeSymbolProvider forwardingOwner && HasOnlyNonWireForwardingMethods(forwardingOwner);
        }

        private static bool HasOnlyNonWireForwardingMethods(NamedTypeSymbolProvider owner) =>
            // Provider collections can be updated by visitors; cache source analysis,
            // not these live eligibility checks.
            owner.Properties.Count == 0 && owner.Fields.Count == 0 && owner.Constructors.Count == 0 && owner.Methods.Count > 0 &&
            GetCustomOwnerSource(owner).HasOnlyForwardingMethods;

        private static CustomOwnerSource GetCustomOwnerSource(NamedTypeSymbolProvider owner) =>
            CustomOwnerSources.GetValue(owner, provider => new(() => AnalyzeCustomOwnerSource(provider))).Value;

        private static CustomOwnerSource AnalyzeCustomOwnerSource(NamedTypeSymbolProvider owner)
        {
            var members = owner.SourceMembers;
            var forwardingMethods = !members.OfType<INamedTypeSymbol>().Any() &&
                members.OfType<IMethodSymbol>().Where(method => !method.IsImplicitlyDeclared).All(IsForwardingMethod);

            // Constructor providers do not retain custom bodies. Only an empty,
            // parameterless this(default) declaration is storage-free here.
            if (members is not [IMethodSymbol { MethodKind: MethodKind.Constructor, IsStatic: false, IsImplicitlyDeclared: false, Parameters.Length: 0 } constructor] ||
                constructor.DeclaringSyntaxReferences is not [var syntax] ||
                syntax.GetSyntax() is not ConstructorDeclarationSyntax
                {
                    ExpressionBody: null,
                    Body.Statements.Count: 0,
                    Initializer: { } initializer
                } || !initializer.ThisOrBaseKeyword.IsKind(SyntaxKind.ThisKeyword) ||
                initializer.ArgumentList.Arguments is not [var argument] || argument.NameColon != null ||
                !(argument.Expression.IsKind(SyntaxKind.DefaultLiteralExpression) || argument.Expression is DefaultExpressionSyntax))
            {
                return new(forwardingMethods, false, null);
            }

            // Resolve a typed default only when constructor compatibility needs it.
            // Its source type is immutable; the projected destination is not cached.
            Lazy<ITypeSymbol?>? argumentType = argument.Expression is DefaultExpressionSyntax
                ? new(() => owner.GetSourceExpressionType(argument.Expression)) : null;
            return new(forwardingMethods, true, argumentType);
        }

        private static bool IsForwardingMethod(IMethodSymbol method) =>
            method.MethodKind == MethodKind.Ordinary && !method.IsStatic && method.ReturnsVoid &&
            method.Parameters is [var parameter] && method.DeclaringSyntaxReferences is [var syntax] &&
            syntax.GetSyntax() is MethodDeclarationSyntax
            {
                Body: null,
                ExpressionBody.Expression: InvocationExpressionSyntax
                {
                    Expression: IdentifierNameSyntax target,
                    ArgumentList.Arguments: [var argument]
                }
            } && target.Identifier.ValueText == parameter.Name && argument.Expression is IdentifierNameSyntax;

        private sealed record CustomOwnerSource(bool HasOnlyForwardingMethods, bool HasOnlyDefaultDelegatingConstructor,
            Lazy<ITypeSymbol?>? DelegatingArgumentType)
        {
            internal bool CanDelegateToParameter(CSharpType parameterType) => HasOnlyDefaultDelegatingConstructor &&
                (DelegatingArgumentType is null || DelegatingArgumentType.Value is { } type && type.GetCSharpType().Equals(parameterType));
        }
    }
}
