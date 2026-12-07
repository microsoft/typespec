// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator
{
    /// <summary>
    /// Pre-write namespace shortening index built once per generation pass from the
    /// compilation (metadata references + custom/shared code) and generated <see cref="TypeProvider"/>s.
    /// Conservatively allows <see cref="CodeWriter"/> to omit <c>global::Namespace.</c> when a
    /// type's simple name is unambiguous and unshadowed in the current type scope.
    /// </summary>
    internal sealed class PreWriteNamespaceShortener
    {
        private const string AmbiguousSentinel = "";

        private static PreWriteNamespaceShortener? _current;

        private readonly Compilation _compilation;
        private readonly Dictionary<(string Name, int Arity), string> _uniqueTypeNamespace;
        private readonly HashSet<string> _namespaceSegments;
        private readonly Dictionary<string, HashSet<string>> _hierarchyMembersCache = new(StringComparer.Ordinal);

        internal static PreWriteNamespaceShortener? Current => _current;

        private PreWriteNamespaceShortener(
            Compilation compilation,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments)
        {
            _compilation = compilation;
            _uniqueTypeNamespace = uniqueTypeNamespace;
            _namespaceSegments = namespaceSegments;
        }

        internal static IDisposable PrepareForGeneration(
            Compilation? compilation,
            IReadOnlyList<TypeProvider> providers)
        {
            var previous = _current;
            if (compilation is null || HasGlobalUsingAlias(compilation))
            {
                _current = null;
                return Disposable.Create(() => _current = previous);
            }

            var uniqueTypeNamespace = new Dictionary<(string Name, int Arity), string>();
            var namespaceSegments = new HashSet<string>(StringComparer.Ordinal);

            CollectCompilationSymbols(compilation, compilation.GlobalNamespace, uniqueTypeNamespace, namespaceSegments);
            CollectGeneratedProviders(providers, uniqueTypeNamespace, namespaceSegments);

            _current = new PreWriteNamespaceShortener(compilation, uniqueTypeNamespace, namespaceSegments);
            return Disposable.Create(() => _current = previous);
        }

        internal HashSet<string> CollectBlockedNames(TypeProvider provider)
        {
            var blocked = new HashSet<string>(StringComparer.Ordinal);
            var visitedProviders = new HashSet<TypeProvider>(ReferenceEqualityComparer.Instance);

            var owner = provider.SerializationProviderOwner ?? provider;
            CollectProviderMembers(provider, blocked, visitedProviders, isRoot: true);
            CollectProviderMembers(owner, blocked, visitedProviders, isRoot: ReferenceEquals(owner, provider));

            foreach (var serialization in owner.SerializationProviders)
            {
                CollectProviderMembers(serialization, blocked, visitedProviders, isRoot: false);
            }

            for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                CollectProviderMembers(declaring, blocked, visitedProviders, isRoot: false);
            }

            // Collect members from custom partial classes and base types in the compilation.
            CollectCompilationTypeHierarchyMembers(owner.Type, blocked);

            return blocked;
        }

        internal bool CanShorten(
            CSharpType type,
            string? currentNamespace,
            HashSet<string>? blockedNames,
            CodeWriter writer)
        {
            if (type.DeclaringType is not null || string.IsNullOrEmpty(type.Namespace))
            {
                return false;
            }

            var name = type.Name;
            if (string.IsNullOrEmpty(name) ||
                StringExtensions.IsCSharpKeyword(name))
            {
                return false;
            }

            if (_namespaceSegments.Contains(name))
            {
                return false;
            }

            var isUnambiguous =
                (_uniqueTypeNamespace.TryGetValue((name, type.Arguments.Count), out var uniqueNs) &&
                 string.Equals(uniqueNs, type.Namespace, StringComparison.Ordinal)) ||
                string.Equals(type.Namespace, currentNamespace, StringComparison.Ordinal);

            if (!isUnambiguous)
            {
                return false;
            }

            if (blockedNames is not null && blockedNames.Contains(name))
            {
                return false;
            }

            if (writer.IsIdentifierInScope(name))
            {
                return false;
            }

            return true;
        }

        private static bool HasGlobalUsingAlias(Compilation compilation)
        {
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (tree.GetRoot() is not CompilationUnitSyntax root)
                {
                    continue;
                }

                foreach (var usingDirective in root.Usings)
                {
                    if (usingDirective.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) &&
                        usingDirective.Alias is not null)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void CollectCompilationSymbols(
            Compilation compilation,
            INamespaceSymbol ns,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments)
        {
            string? nsFullName = null;
            if (!ns.IsGlobalNamespace)
            {
                namespaceSegments.Add(ns.Name);
                nsFullName = ns.ToDisplayString();
            }

            foreach (var type in ns.GetTypeMembers())
            {
                if (type.DeclaredAccessibility == Accessibility.Public ||
                    SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly))
                {
                    RecordType(type.Name, type.Arity, nsFullName ?? string.Empty, uniqueTypeNamespace);
                }
            }

            foreach (var childNs in ns.GetNamespaceMembers())
            {
                CollectCompilationSymbols(compilation, childNs, uniqueTypeNamespace, namespaceSegments);
            }
        }

        private static void CollectGeneratedProviders(
            IReadOnlyList<TypeProvider> providers,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments)
        {
            foreach (var provider in providers)
            {
                RecordProvider(provider, uniqueTypeNamespace, namespaceSegments);
                foreach (var serialization in provider.SerializationProviders)
                {
                    RecordProvider(serialization, uniqueTypeNamespace, namespaceSegments);
                }
            }
        }

        private static void RecordProvider(
            TypeProvider provider,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments)
        {
            var ns = provider.Type.Namespace;
            if (!string.IsNullOrEmpty(ns))
            {
                foreach (var segment in ns.Split('.'))
                {
                    if (segment.Length > 0)
                    {
                        namespaceSegments.Add(segment);
                    }
                }
            }

            if (provider.DeclaringTypeProvider is null)
            {
                RecordType(provider.Type.Name, provider.Type.Arguments.Count, ns, uniqueTypeNamespace);
            }
        }

        private static void RecordType(
            string name,
            int arity,
            string nsFullName,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace)
        {
            var key = (name, arity);
            if (uniqueTypeNamespace.TryGetValue(key, out var existing))
            {
                if (!string.Equals(existing, nsFullName, StringComparison.Ordinal))
                {
                    uniqueTypeNamespace[key] = AmbiguousSentinel;
                }
            }
            else
            {
                uniqueTypeNamespace[key] = nsFullName;
            }
        }

        private static void CollectProviderMembers(
            TypeProvider? provider,
            HashSet<string> blocked,
            HashSet<TypeProvider> visited,
            bool isRoot)
        {
            if (provider is null || !visited.Add(provider))
            {
                return;
            }

            if (!isRoot && provider.DeclaringTypeProvider is not null)
            {
                blocked.Add(provider.Type.Name);
            }

            foreach (var typeArg in provider.Type.Arguments)
            {
                blocked.Add(typeArg.Name);
            }

            foreach (var field in provider.Fields)
            {
                blocked.Add(field.Name);
            }

            foreach (var property in provider.Properties)
            {
                blocked.Add(property.Name);
            }

            foreach (var ctor in provider.Constructors)
            {
                foreach (var param in ctor.Signature.Parameters)
                {
                    blocked.Add(param.Name);
                }
            }

            foreach (var method in provider.Methods)
            {
                blocked.Add(method.Signature.Name);
                foreach (var param in method.Signature.Parameters)
                {
                    blocked.Add(param.Name);
                }
                if (method.Signature.GenericArguments is { } genericArgs)
                {
                    foreach (var genericArg in genericArgs)
                    {
                        blocked.Add(genericArg.Name);
                    }
                }
            }

            foreach (var nested in provider.NestedTypes)
            {
                blocked.Add(nested.Type.Name);
                CollectProviderMembers(nested, blocked, visited, isRoot: false);
            }

            if (provider.CustomCodeView is { } customView)
            {
                CollectProviderMembers(customView, blocked, visited, isRoot: false);
            }
        }

        private void CollectCompilationTypeHierarchyMembers(CSharpType type, HashSet<string> blocked)
        {
            var current = type;
            var visitedTypes = new HashSet<string>(StringComparer.Ordinal);
            while (current is not null)
            {
                var metadataName = GetMetadataName(current);
                if (!visitedTypes.Add(metadataName))
                {
                    break;
                }

                if (!_hierarchyMembersCache.TryGetValue(metadataName, out var cached))
                {
                    cached = new HashSet<string>(StringComparer.Ordinal);
                    if (_compilation.GetTypeByMetadataName(metadataName) is { } symbol)
                    {
                        CollectSymbolHierarchyMembers(symbol, cached);
                    }
                    _hierarchyMembersCache[metadataName] = cached;
                }

                blocked.UnionWith(cached);
                current = current.BaseType;
            }
        }

        private static void CollectSymbolHierarchyMembers(INamedTypeSymbol? symbol, HashSet<string> blocked)
        {
            for (var current = symbol; current is not null; current = current.BaseType)
            {
                foreach (var typeParam in current.TypeParameters)
                {
                    blocked.Add(typeParam.Name);
                }

                foreach (var member in current.GetMembers())
                {
                    if (!member.IsImplicitlyDeclared && member.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Method or SymbolKind.Event or SymbolKind.NamedType)
                    {
                        blocked.Add(member.Name);
                    }
                }
            }
        }

        private static string GetMetadataName(CSharpType type)
        {
            var name = type.Arguments.Count > 0 ? $"{type.Name}`{type.Arguments.Count}" : type.Name;
            return string.IsNullOrEmpty(type.Namespace) ? name : $"{type.Namespace}.{name}";
        }
    }
}
