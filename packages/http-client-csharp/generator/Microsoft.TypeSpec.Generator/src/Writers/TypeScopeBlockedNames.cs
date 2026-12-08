// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Microsoft.TypeSpec.Generator
{
    internal readonly record struct TypeScopeBlockedNames(
        HashSet<string> TypeNames,
        HashSet<string> ValueNames,
        Dictionary<string, string?> ColorColorPropertyTypes)
    {
        internal static TypeScopeBlockedNames CreateEmpty() =>
            new(
                new HashSet<string>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal),
                new Dictionary<string, string?>(StringComparer.Ordinal));

        internal static TypeScopeBlockedNames CloneFrom(TypeScopeBlockedNames source) =>
            new(
                new HashSet<string>(source.TypeNames, StringComparer.Ordinal),
                new HashSet<string>(source.ValueNames, StringComparer.Ordinal),
                new Dictionary<string, string?>(source.ColorColorPropertyTypes, StringComparer.Ordinal));

        internal void AddColorColorProperty(string name, string fullMetadataName)
        {
            ValueNames.Add(name);
            if (ColorColorPropertyTypes.TryGetValue(name, out var existing))
            {
                if (!string.Equals(existing, fullMetadataName, StringComparison.Ordinal))
                {
                    ColorColorPropertyTypes[name] = null;
                }
            }
            else
            {
                ColorColorPropertyTypes[name] = fullMetadataName;
            }
        }

        internal void AddNonColorColorValue(string name)
        {
            ValueNames.Add(name);
            ColorColorPropertyTypes[name] = null;
        }

        internal bool MatchesColorColorProperty(string name, string fullMetadataName) =>
            ColorColorPropertyTypes.TryGetValue(name, out var existing) &&
            string.Equals(existing, fullMetadataName, StringComparison.Ordinal);

        internal void UnionWith(TypeScopeBlockedNames other)
        {
            TypeNames.UnionWith(other.TypeNames);
            ValueNames.UnionWith(other.ValueNames);
            foreach (var (name, metadataName) in other.ColorColorPropertyTypes)
            {
                if (metadataName is null)
                {
                    ColorColorPropertyTypes[name] = null;
                }
                else
                {
                    AddColorColorProperty(name, metadataName);
                }
            }
        }
    }
}
