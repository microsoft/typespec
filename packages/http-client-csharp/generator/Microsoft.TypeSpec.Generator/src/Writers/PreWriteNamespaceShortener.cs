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

        internal TypeScopeBlockedNames CollectBlockedNames(TypeProvider provider) =>
            TypeScopeBlockedNameCollector.Collect(provider, _index);

        internal bool TryGetShortenedName(
            CSharpType type,
            string? currentNamespace,
            TypeScopeBlockedNames? blockedNames,
            CodeWriter writer,
            bool isTypeOnlyPosition,
            bool isAttributeType,
            bool isStaticReceiver,
            out string shortenedName)
        {
            shortenedName = string.Empty;
            if (string.IsNullOrEmpty(currentNamespace) || string.IsNullOrEmpty(type.Namespace))
            {
                return false;
            }

            var name = type.Name;
            if (string.IsNullOrEmpty(name) || StringExtensions.IsCSharpKeyword(name))
            {
                return false;
            }

            if (type.DeclaringType is { } declaringType)
            {
                if (isAttributeType || declaringType.Arguments.Count > 0)
                {
                    return false;
                }

                // Inside the declaring type itself (e.g., ServiceVersion inside ClientOptions,
                // or CollectionResult inside Client): emit unqualified nested type name when not shadowed.
                var declaringMetadataName = CompilationTypeNameIndex.GetFullMetadataName(declaringType);
                if (writer.IsEnclosingType(declaringMetadataName) &&
                    (isTypeOnlyPosition || ((blockedNames is null || !blockedNames.Value.ValueNames.Contains(name)) && !writer.IsIdentifierInScope(name))))
                {
                    shortenedName = name;
                    return true;
                }

                if (TryGetShortenedName(declaringType, currentNamespace, blockedNames, writer, isTypeOnlyPosition, isAttributeType: false, isStaticReceiver: false, out var shortenedDeclaring))
                {
                    shortenedName = $"{shortenedDeclaring}.{name}";
                    return true;
                }

                return false;
            }

            if (CanShortenUnqualified(type, name, currentNamespace, blockedNames, writer, isTypeOnlyPosition, isAttributeType, isStaticReceiver))
            {
                shortenedName = name;
                return true;
            }

            if (!isAttributeType &&
                _index.TryGetRelativeNamespaceQualifier(type.Namespace, currentNamespace, out var qualifier, out var firstSegment) &&
                !IsQualifierShadowed(firstSegment, blockedNames, writer, isTypeOnlyPosition))
            {
                shortenedName = $"{qualifier}.{name}";
                return true;
            }

            return false;
        }

        private bool CanShortenUnqualified(
            CSharpType type,
            string name,
            string currentNamespace,
            TypeScopeBlockedNames? blockedNames,
            CodeWriter writer,
            bool isTypeOnlyPosition,
            bool isAttributeType,
            bool isStaticReceiver)
        {
            if (type.Arguments.Count == 0 && _index.HasNamespaceCollisionInScope(name, currentNamespace))
            {
                return false;
            }

            // Avoid CS1614 inside [Attribute] syntax when both [Foo] and [FooAttribute] exist.
            if (isAttributeType && _index.HasAttributeSuffixCollision(name, type.Arguments.Count))
            {
                return false;
            }

            var isGloballyUnique =
                _index.IsUniqueInNamespace(name, type.Arguments.Count, type.Namespace) ||
                string.Equals(type.Namespace, currentNamespace, StringComparison.Ordinal) ||
                (type.IsFrameworkType && !_index.ContainsTypeName(name, type.Arguments.Count));

            var usedOptimisticMultiNamespace = false;
            if (!isGloballyUnique)
            {
                if (!writer.AllowMultiNamespaceShortening ||
                    !_index.CanOptimisticallyShortenMultiNamespace(name, type.Arguments.Count, type.Namespace, currentNamespace, writer.UsingNamespaces))
                {
                    return false;
                }

                usedOptimisticMultiNamespace = true;
            }

            if (blockedNames is { } blocked)
            {
                if (blocked.TypeNames.Contains(name))
                {
                    return false;
                }

                if (isAttributeType &&
                    (blocked.TypeNames.Contains(name + "Attribute") || blocked.ValueNames.Contains(name + "Attribute")))
                {
                    return false;
                }

                if (!isTypeOnlyPosition && blocked.ValueNames.Contains(name))
                {
                    if (!isStaticReceiver ||
                        !blocked.MatchesColorColorProperty(name, CompilationTypeNameIndex.GetFullMetadataName(type)))
                    {
                        return false;
                    }
                }
            }

            if (!isTypeOnlyPosition && writer.IsIdentifierInScope(name))
            {
                return false;
            }

            if (usedOptimisticMultiNamespace)
            {
                writer.RecordOptimisticShortenedType(name, type.Arguments.Count, type.Namespace);
            }

            return true;
        }

        private static bool IsQualifierShadowed(
            string qualifier,
            TypeScopeBlockedNames? blockedNames,
            CodeWriter writer,
            bool isTypeOnlyPosition)
        {
            if (blockedNames is { } blocked)
            {
                if (blocked.TypeNames.Contains(qualifier))
                {
                    return true;
                }

                if (!isTypeOnlyPosition && blocked.ValueNames.Contains(qualifier))
                {
                    return true;
                }
            }

            return !isTypeOnlyPosition && writer.IsIdentifierInScope(qualifier);
        }

        internal bool HasOptimisticConflict(
            IReadOnlyList<(string Name, int Arity, string Namespace)> optimisticTypes,
            string? currentNamespace,
            HashSet<string> usingNamespaces)
        {
            for (int i = 0; i < optimisticTypes.Count; i++)
            {
                var (name, arity, ns) = optimisticTypes[i];
                if (_index.HasCollidingNamespaceInScope(name, arity, ns, currentNamespace, usingNamespaces))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
