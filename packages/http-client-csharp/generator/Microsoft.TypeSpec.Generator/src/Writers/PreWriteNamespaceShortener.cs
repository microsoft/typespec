// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator
{
    /// <summary>
    /// Coordinates pre-write namespace shortening for a generation pass.
    /// Conservatively allows <see cref="CodeWriter"/> to omit <c>global::Namespace.</c> when a
    /// type's simple name is unambiguous and not shadowed in the current type scope.
    /// </summary>
    internal sealed class PreWriteNamespaceShortener
    {
        // Independent generation passes must not overlap within the same process.
        private static PreWriteNamespaceShortener? _current;

        private readonly CompilationTypeNameIndex _index;

        internal static PreWriteNamespaceShortener? Current => _current;

        private PreWriteNamespaceShortener(CompilationTypeNameIndex index)
        {
            _index = index;
        }

        internal static void PrepareForGeneration(
            Compilation? compilation,
            IReadOnlyList<TypeProvider> providers)
        {
            if (compilation is null ||
                CodeModelGenerator.Instance.Configuration.DisableRoslynReduce ||
                CodeModelGenerator.Instance.Rewriters.Count > 0)
            {
                _current = null;
                return;
            }

            var index = CompilationTypeNameIndex.TryBuild(compilation, providers);
            _current = index is not null ? new PreWriteNamespaceShortener(index) : null;
        }

        internal HashSet<string> CollectBlockedNames(TypeProvider provider) =>
            TypeScopeBlockedNameCollector.Collect(provider, _index);

        internal HashSet<string>? CollectCrefBasePrivateNames(TypeProvider provider) =>
            TypeScopeBlockedNameCollector.CollectCrefBasePrivateNames(provider, _index);

        internal bool CanShorten(
            CSharpType type,
            string? currentNamespace,
            HashSet<string>? blockedNames,
            CodeWriter writer,
            bool isCref = false)
        {
            if (string.IsNullOrEmpty(currentNamespace) ||
                type.DeclaringType is not null ||
                string.IsNullOrEmpty(type.Namespace))
            {
                return false;
            }

            var name = type.Name;
            if (string.IsNullOrEmpty(name) ||
                !TypeScopeBlockedNameCollector.IsSimpleAsciiIdentifier(name) ||
                StringExtensions.IsCSharpKeyword(name))
            {
                return false;
            }

            if (_index.IsNamespaceSegment(name))
            {
                return false;
            }

            // Avoid CS1614 when both [Foo] and [FooAttribute] (or [FooAttribute] and [FooAttributeAttribute]) exist.
            if (_index.HasAttributeSuffixCollision(name, type.Arguments.Count))
            {
                return false;
            }

            var isUnambiguous =
                _index.IsUniqueInNamespace(name, type.Arguments.Count, type.Namespace) ||
                string.Equals(
                    TypeScopeBlockedNameCollector.NormalizeNamespace(type.Namespace),
                    TypeScopeBlockedNameCollector.NormalizeNamespace(currentNamespace),
                    StringComparison.Ordinal);

            if (!isUnambiguous)
            {
                return false;
            }

            if (isCref && _index.HasInaccessibleType(name, type.Arguments.Count))
            {
                return false;
            }

            if (blockedNames is not null &&
                (blockedNames.Contains(name) || blockedNames.Contains(name + "Attribute")))
            {
                return false;
            }

            if (isCref &&
                writer.GetCrefBasePrivateNames() is { } crefPrivateNames &&
                (crefPrivateNames.Contains(name) || crefPrivateNames.Contains(name + "Attribute")))
            {
                return false;
            }

            return !writer.IsIdentifierInScope(name);
        }
    }
}
