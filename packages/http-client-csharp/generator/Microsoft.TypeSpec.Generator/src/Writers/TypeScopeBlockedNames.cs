// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Microsoft.TypeSpec.Generator
{
    internal readonly record struct TypeScopeBlockedNames(
        HashSet<string> TypeNames,
        HashSet<string> ValueNames)
    {
        internal static TypeScopeBlockedNames CreateEmpty() =>
            new(
                new HashSet<string>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal));

        internal static TypeScopeBlockedNames CloneFrom(TypeScopeBlockedNames source) =>
            new(
                new HashSet<string>(source.TypeNames, StringComparer.Ordinal),
                new HashSet<string>(source.ValueNames, StringComparer.Ordinal));

        internal void UnionWith(TypeScopeBlockedNames other)
        {
            TypeNames.UnionWith(other.TypeNames);
            ValueNames.UnionWith(other.ValueNames);
        }
    }
}
