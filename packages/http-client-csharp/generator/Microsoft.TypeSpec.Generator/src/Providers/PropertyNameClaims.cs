// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator.Providers
{
    internal sealed class PropertyNameClaims
    {
        private readonly Dictionary<string, InputProperty?> _names = new(StringComparer.Ordinal);
        private readonly Dictionary<string, InputProperty?> _parameterNames = new(StringComparer.Ordinal);
        private readonly HashSet<string> _rawNames = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PropertyProvider> _previousProperties = new(StringComparer.Ordinal);
        private readonly TypeProvider? _customView;
        private readonly TypeProvider? _previousView;
        private readonly string _typeName;

        internal string PreviousTypeName { get; }
        internal IEnumerable<PropertyProvider> PreviousProperties => _previousProperties.Values;

        internal PropertyNameClaims(TypeProvider enclosingType, IEnumerable<InputProperty> inputs)
        {
            _typeName = enclosingType.Name;
            _customView = enclosingType.CustomCodeView;
            _previousView = enclosingType.LastContractView;
            PreviousTypeName = _previousView?.Name ?? _typeName;
            var properties = inputs.ToArray();
            foreach (var input in properties)
            {
                var name = input.IsExactName ? input.Name : input.Name.ToIdentifierName();
                AddClaim(_names, input.Name, input);
                _rawNames.Add(input.Name);
                var adjusted = Adjust(name, _typeName);
                AddClaim(_names, adjusted, input);
                _rawNames.Add(adjusted);
                AddClaim(_parameterNames, adjusted.ToVariableName(), input);
            }
            foreach (var input in properties)
            {
                var name = input.IsExactName ? input.Name : input.Name.ToIdentifierName();
                if (!input.IsExactName)
                {
                    AddAlias(Adjust(name.NormalizeLegacyCSharpAcronyms(input.Type.IsDateTimeInputType()), _typeName), input);
                    AddAlias(Adjust(name.NormalizeCSharpAcronyms(input.Type.IsDateTimeInputType()), _typeName), input);
                }
                if (PreviousTypeName != _typeName)
                {
                    AddAlias(Adjust(name, PreviousTypeName), input);
                    if (!input.IsExactName)
                    {
                        AddAlias(Adjust(name.NormalizeLegacyCSharpAcronyms(input.Type.IsDateTimeInputType()), PreviousTypeName), input);
                        AddAlias(Adjust(name.NormalizeCSharpAcronyms(input.Type.IsDateTimeInputType()), PreviousTypeName), input);
                    }
                }
            }
            foreach (var property in _customView?.Properties ?? [])
            {
                AddCustomClaim(property.Name, property.OriginalName);
            }
            foreach (var field in _customView?.Fields ?? [])
            {
                AddCustomClaim(field.Name, field.OriginalName);
            }
            foreach (var property in _previousView?.Properties ?? [])
            {
                if (MethodSignatureHelper.IsPublicApi(property.Modifiers, property.Attributes))
                {
                    _previousProperties.TryAdd(property.Name, property);
                }
            }
        }

        internal bool Matches(TypeProvider type)
            => _typeName == type.Name && ReferenceEquals(_customView, type.CustomCodeView) &&
                ReferenceEquals(_previousView, type.LastContractView);

        internal PropertyProvider? FindPrevious(string name)
            => _previousProperties.TryGetValue(name, out var property) ? property : null;

        internal bool IsClaimed(string name, InputProperty input)
            => _names.TryGetValue(name, out var owner) && !ReferenceEquals(owner, input);

        internal bool IsParameterClaimed(string name, InputProperty input)
            => _parameterNames.TryGetValue(name.ToVariableName(), out var owner) && !ReferenceEquals(owner, input);

        internal void Reserve(string name, InputProperty input)
        {
            _names[name] = input;
            _parameterNames[name.ToVariableName()] = input;
        }

        private void AddAlias(string name, InputProperty input)
        {
            if (!_rawNames.Contains(name))
            {
                AddClaim(_names, name, input);
            }
        }

        private void AddCustomClaim(string name, string? originalName)
        {
            _names.TryGetValue(originalName ?? name, out var owner);
            AddClaim(_names, name, owner);
        }

        private static string Adjust(string name, string typeName) => name == typeName ? name + "Property" : name;

        private static void AddClaim(Dictionary<string, InputProperty?> names, string name, InputProperty? owner)
        {
            if (names.TryGetValue(name, out var previous) && !ReferenceEquals(previous, owner))
            {
                names[name] = null;
            }
            else
            {
                names.TryAdd(name, owner);
            }
        }
    }
}
