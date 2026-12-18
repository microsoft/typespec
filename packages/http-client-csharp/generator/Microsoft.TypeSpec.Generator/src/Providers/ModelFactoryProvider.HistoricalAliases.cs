// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Providers
{
    public partial class ModelFactoryProvider
    {
        // A handwritten wire-path alias is an explicit conversion/storage contract.
        // Invoke that contract from a constructor in the same partial model rather
        // than guessing that Uri/string or byte[]/BinaryData are interchangeable.
        private static ValueExpression BuildHistoricalAliasConstruction(ModelProvider model, ConstructorProvider wireConstructor,
            IReadOnlyList<ValueExpression> arguments, FactoryParameterBindings bindings)
        {
            if (model.CustomCodeView is not NamedTypeSymbolProvider custom)
            {
                return New.Instance(model.Type, arguments);
            }
            var aliases = new List<PropertyProvider>();
            foreach (var property in custom.Properties)
            {
                if (property.Modifiers.HasFlag(MethodSignatureModifiers.Static) ||
                    string.IsNullOrEmpty(PropertyFlattening.GetHistoricalWirePath(property)))
                {
                    continue;
                }
                var symbol = custom.SourceMembers.OfType<IPropertySymbol>().SingleOrDefault(symbol => symbol.Name == property.Name);
                if (symbol is null || symbol.IsIndexer || symbol.IsStatic || symbol.SetMethod?.IsInitOnly == true ||
                    symbol.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() is not PropertyDeclarationSyntax declaration)
                {
                    continue;
                }
                var autoGetter = symbol.SetMethod is null && declaration.ExpressionBody is null &&
                    declaration.AccessorList?.Accessors.All(accessor => accessor.Body is null && accessor.ExpressionBody is null) == true;
                if (symbol.SetMethod is null && !autoGetter)
                {
                    continue;
                }
                aliases.Add(property);
            }
            // Every historical overload shares one deterministic bridge signature.
            // Different subsets of same-typed aliases must not create constructors
            // differing only in parameter names (which C# cannot overload).
            var sources = aliases.Select(property => bindings.UnusedParameters.Where(source =>
                property.Name.ToVariableName() == source.Name &&
                HaveSameEmittedFactoryType(property.Type, source.Type, ignoreRootNullable: true) &&
                bindings.IsUniqueCustomWireSource(source, PropertyFlattening.GetHistoricalWirePath(property)!)).Take(2).ToArray())
                .Select(matches => matches is [var match] ? match : null).ToArray();
            if (sources.All(source => source is null))
            {
                return New.Instance(model.Type, arguments);
            }
            var parameterNames = wireConstructor.Signature.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
            var aliasParameters = new List<ParameterProvider>();
            for (var index = 0; index < aliases.Count; index++)
            {
                var alias = aliases[index];
                var name = alias.Name.ToVariableName() + "CompatibilityValue";
                while (!parameterNames.Add(name)) { name += "1"; }
                aliasParameters.Add(new ParameterProvider(name, alias.Description ?? FormattableStringHelpers.Empty,
                    alias.Type.IsValueType ? alias.Type.WithNullable(true) : alias.Type));
                if (sources[index] is { } source) { bindings.Record(source, alias.AsParameter); }
            }
            var wireParameters = wireConstructor.Signature.Parameters.Select(parameter =>
            {
                var clone = CloneFactoryParameter(parameter);
                clone.DefaultValue = null;
                return clone;
            }).ToArray();
            var parameters = wireParameters.Concat(aliasParameters).ToArray();
            var existing = model.Constructors.FirstOrDefault(constructor => constructor.Signature.Parameters.Count == parameters.Length &&
                constructor.Signature.Parameters.Zip(parameters).All(pair => pair.First.Name == pair.Second.Name &&
                    HaveSameEmittedFactoryType(pair.First.Type, pair.Second.Type)));
            if (existing is null)
            {
                var body = new List<MethodBodyStatement>();
                for (var index = 0; index < aliases.Count; index++)
                {
                    ValueExpression value = aliasParameters[index];
                    if (aliases[index].Type.IsValueType && !aliases[index].Type.IsNullable)
                    {
                        value = value.Property("Value");
                    }
                    var assignment = This.Property(aliases[index].Name).Assign(value).Terminate();
                    var isObsolete = custom.SourceMembers.OfType<IPropertySymbol>()
                        .SingleOrDefault(symbol => symbol.Name == aliases[index].Name)?
                        .GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == typeof(ObsoleteAttribute).FullName) == true;
                    MethodBodyStatement guarded = new IfStatement(aliasParameters[index].IsNot(Null)) { assignment };
                    if (isObsolete)
                    {
                        guarded = new SuppressionStatement(guarded, Literal("CS0618"), "Historical compatibility bridge assigns obsolete alias.");
                    }
                    body.Add(guarded);
                }
                var constructor = new ConstructorProvider(new ConstructorSignature(model.Type, null, MethodSignatureModifiers.Internal,
                    parameters, initializer: new ConstructorInitializer(false, wireParameters.Select(parameter => (ValueExpression)parameter).ToArray())),
                    new MethodBodyStatements(body), model);
                model.Update(constructors: [.. model.Constructors, constructor]);
            }
            return New.Instance(model.Type, arguments.Concat(sources.Select((source, index) => source is not null
                ? (ValueExpression)source : Default.CastTo(aliasParameters[index].Type))).ToArray());
        }
    }
}
