// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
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
        // Historical scalars can move into ordinary model-valued properties without
        // those properties becoming flattened. Plan against the owner's actual wire
        // constructors; never search unrelated models or bind by type alone.
        private sealed class HistoricalFactoryArguments
        {
            private readonly List<HistoricalSlot> _slots = [];
            private readonly Dictionary<HistoricalSlot, ParameterProvider> _matches = [];
            private readonly FactoryParameterBindings _bindings;
            private readonly IReadOnlyList<ParameterProvider> _parameters;

            internal HistoricalFactoryArguments(IReadOnlyList<ParameterProvider> parameters, ConstructorProvider constructor,
                HashSet<ParameterProvider> reserved, FactoryParameterBindings bindings)
            {
                _bindings = bindings;
                _parameters = parameters;
                foreach (var slot in constructor.Signature.Parameters)
                {
                    Discover(slot, [], []);
                }
                foreach (var slot in _slots)
                {
                    if (bindings.FindExistingValue(slot.Parameter, slot.Path) is { } source)
                    {
                        _matches.Add(slot, source);
                    }
                }
                for (var pass = 0; pass < 4; pass++)
                {
                    var claims = new List<(HistoricalSlot Destination, ParameterProvider Source)>();
                    var claimedSources = _matches.Values.ToHashSet();
                    foreach (var parameter in parameters.Where(parameter => !reserved.Contains(parameter) && !claimedSources.Contains(parameter)))
                    {
                        var destinations = _slots.Where(slot => !HasBoundParent(slot) && Matches(parameter, slot)).Take(2).ToArray();
                        if (destinations is [var destination] && destination.Path.Count > 1 && !_matches.ContainsKey(destination))
                        {
                            claims.Add((destination, parameter));
                        }
                    }
                    var added = false;
                    foreach (var group in claims.GroupBy(claim => claim.Destination))
                    {
                        var linked = group.Where(claim => claim.Source.Property is not null).ToArray();
                        var candidates = linked.Length > 0 ? linked : group.ToArray();
                        if (candidates is [var claim])
                        {
                            _matches.Add(claim.Destination, claim.Source);
                            added = true;
                        }
                    }
                    if (!added)
                    {
                        break;
                    }
                }
                foreach (var slot in _matches.Keys.Where(HasBoundParent).ToArray())
                {
                    _matches.Remove(slot);
                }
            }

            internal bool CanBindCustomAlias(ParameterProvider parameter, string path)
            {
                // Compare actual destinations, not raw attribute strings: legacy
                // compressed paths and full paths may identify the same wire slot.
                var destinations = _slots.Where(slot => slot.Parameter.Property?.WireInfo is not null &&
                    PropertyFlattening.MatchesHistoricalWirePath(path, slot.Path)).Take(2).ToArray();
                return destinations is [var destination] && !HasBoundParent(destination) &&
                    _parameters.Where(source => _bindings.GetCustomWirePath(source) is { } sourcePath &&
                        PropertyFlattening.MatchesHistoricalWirePath(sourcePath, destination.Path)).ToArray() is [var unique] &&
                    ReferenceEquals(unique, parameter);
            }

            private bool HasBoundParent(HistoricalSlot slot) => _matches.Keys.Any(parent =>
                parent.Path.Count < slot.Path.Count && slot.Path.Take(parent.Path.Count).SequenceEqual(parent.Path));

            internal bool TryBuild(ParameterProvider parameter, IReadOnlyList<PropertyProvider> parents,
                [NotNullWhen(true)] out ValueExpression? value, out IReadOnlyList<ParameterProvider> consumed)
            {
                var slot = _slots.SingleOrDefault(slot => ReferenceEquals(slot.Parameter, parameter) &&
                    slot.Path.Count == parents.Count + 1 && slot.Path.Take(parents.Count).SequenceEqual(parents));
                var used = new List<ParameterProvider>();
                value = slot?.Model is not null ? Build(slot, used) : null;
                consumed = used;
                return value is not null && used.Count > 0;
            }

            private HistoricalSlot Discover(ParameterProvider parameter, IReadOnlyList<PropertyProvider> parents,
                HashSet<ModelProvider> visiting)
            {
                var path = parameter.Property is { } property ? parents.Append(property).ToArray() : parents;
                var slot = new HistoricalSlot(parameter, path);
                _slots.Add(slot);
                if (parameter.Property?.InputProperty is not { } input || parameter.Property.WireInfo is null ||
                    PropertyFlattening.GetModel(input.Type) is not { } modelInput ||
                    CodeModelGenerator.Instance.TypeFactory.CreateModel(modelInput) is not { IsExternal: false } model ||
                    model.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract) ||
                    !HaveSameEmittedFactoryType(model.Type, parameter.Type, ignoreRootNullable: true) || !visiting.Add(model))
                {
                    return slot;
                }
                var (_, constructor) = GetBinaryDataParamAndFullCtorForFactoryMethod(model);
                if (constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal) ||
                    constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                {
                    slot.Model = model;
                    slot.Children = constructor.Signature.Parameters.Select(child => Discover(child, path, visiting)).ToArray();
                }
                visiting.Remove(model);
                return slot;
            }

            private bool Matches(ParameterProvider parameter, HistoricalSlot slot)
            {
                if (slot.Parameter.Property is not { } property ||
                    (property.WireInfo is null && !property.IsAdditionalProperties) ||
                    !IsCompatibleFactoryParameter(parameter.Type, slot.Parameter))
                {
                    return false;
                }
                if (parameter.Property is { } source)
                {
                    return ReferenceEquals(source, property) || source.InputProperty is not null &&
                        ReferenceEquals(source.InputProperty, property.InputProperty);
                }
                if (_bindings.GetCustomWirePath(parameter) is { } path)
                {
                    return PropertyFlattening.MatchesHistoricalWirePath(path, slot.Path);
                }
                var name = parameter.Name.NormalizeCSharpAcronyms(useCamelCase: true).ToVariableName();
                return SameName(slot.Parameter.Name) ||
                    property.WireInfo?.SerializedName is { } wireName && SameName(wireName) ||
                    property.InputProperty is { } input && SameName(input.Name) ||
                    slot.Path.Count > 1 && (SameName(PropertyFlattening.GetSafeFlattenedName(slot.Path[^2], property)) ||
                        SameName(slot.Path[^2].Name + property.Name));

                bool SameName(string candidate) => string.Equals(name,
                    candidate.NormalizeCSharpAcronyms(useCamelCase: true).ToVariableName(), StringComparison.OrdinalIgnoreCase);
            }

            private ValueExpression Build(HistoricalSlot slot, List<ParameterProvider> consumed)
            {
                var parameter = slot.Parameter;
                if (_matches.TryGetValue(slot, out var source))
                {
                    consumed.Add(source);
                    _bindings.Record(source, parameter);
                    if (IsNonReadOnlyMemoryList(source))
                    {
                        return source.NullCoalesce(New.Instance(source.Type.PropertyInitializationType)).ToList();
                    }
                    if (source.Type.IsDictionary)
                    {
                        return BuildLegacyDictionaryArgument(source, parameter.Type);
                    }
                    return source.Type.IsValueType && source.Type.IsNullable && !parameter.Type.IsNullable
                        ? source.Invoke("GetValueOrDefault") : source;
                }
                if (slot.Model is { } model)
                {
                    var used = new List<ParameterProvider>();
                    var arguments = slot.Children.Select(child => Build(child, used)).ToArray();
                    if (used.Count > 0)
                    {
                        consumed.AddRange(used);
                        ValueExpression value = New.Instance(model.Type, arguments);
                        if ((slot.Path.Count == 1 || parameter.Type.IsNullable || parameter.Property?.WireInfo?.IsRequired == false) &&
                            used.All(source => source.Type.IsNullable || !source.Type.IsValueType))
                        {
                            var missing = used.Distinct().Select(source => (ValueExpression)new BinaryOperatorExpression("is", source, Null, AddParentheses: false))
                                .Aggregate((left, right) => left.As<bool>().And(right));
                            value = new TernaryConditionalExpression(missing, Default, value);
                        }
                        return value;
                    }
                }
                return parameter.Property?.Body is AutoPropertyBody { InitializationExpression: { } initializer }
                    ? initializer : (parameter.DefaultValue ?? Default).CastTo(parameter.Type.ApplyInputSpecProperty(parameter.Property?.InputProperty));
            }

            private sealed class HistoricalSlot(ParameterProvider parameter, IReadOnlyList<PropertyProvider> path)
            {
                internal ParameterProvider Parameter { get; } = parameter;
                internal IReadOnlyList<PropertyProvider> Path { get; } = path;
                internal ModelProvider? Model { get; set; }
                internal HistoricalSlot[] Children { get; set; } = [];
            }
        }
    }
}
