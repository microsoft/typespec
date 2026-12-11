// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;

namespace Microsoft.TypeSpec.Generator
{
    /// <summary>
    /// Immutable index of accessible compilation types, generated <see cref="TypeProvider"/>s,
    /// namespace segments, and cached compilation base-type member names built once per generation pass.
    /// </summary>
    internal sealed class CompilationTypeNameIndex
    {
        private const string AmbiguousSentinel = "\0";

        private readonly Compilation _compilation;
        private readonly Dictionary<(string Name, int Arity), string> _uniqueTypeNamespace;
        private readonly HashSet<(string Name, int Arity)> _inaccessibleTypes;
        private readonly HashSet<string> _namespaceSegments;
        private readonly Dictionary<string, TypeProvider> _generatedProvidersByMetadataName;
        // Writers in a generation session access these lazy caches sequentially.
        private readonly Dictionary<(string MetadataName, bool IncludePrivate), HashSet<string>> _hierarchyMembersCache = new();
        private readonly Dictionary<string, HashSet<string>> _basePrivateMembersCache = new(StringComparer.Ordinal);

        internal HashSet<string> ObjectMemberNames { get; }

        private CompilationTypeNameIndex(
            Compilation compilation,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<(string Name, int Arity)> inaccessibleTypes,
            HashSet<string> namespaceSegments,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName,
            HashSet<string> objectMemberNames)
        {
            _compilation = compilation;
            _uniqueTypeNamespace = uniqueTypeNamespace;
            _inaccessibleTypes = inaccessibleTypes;
            _namespaceSegments = namespaceSegments;
            _generatedProvidersByMetadataName = generatedProvidersByMetadataName;
            ObjectMemberNames = objectMemberNames;
        }

        internal static CompilationTypeNameIndex? TryBuild(
            Compilation? compilation,
            IReadOnlyList<TypeProvider> providers)
        {
            if (compilation is null || HasGlobalUsingAliasOrStatic(compilation))
            {
                return null;
            }

            var uniqueTypeNamespace = new Dictionary<(string Name, int Arity), string>();
            var inaccessibleTypes = new HashSet<(string Name, int Arity)>();
            var namespaceSegments = new HashSet<string>(StringComparer.Ordinal);
            var generatedProvidersByMetadataName = new Dictionary<string, TypeProvider>(StringComparer.Ordinal);

            CollectCompilationSymbols(compilation, compilation.GlobalNamespace, uniqueTypeNamespace, inaccessibleTypes, namespaceSegments);
            CollectGeneratedProviders(providers, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);

            var objectMemberNames = new HashSet<string>(StringComparer.Ordinal);
            if (compilation.GetSpecialType(SpecialType.System_Object) is { } objectSymbol)
            {
                CollectSymbolHierarchyMembers(objectSymbol, objectMemberNames);
            }

            return new CompilationTypeNameIndex(
                compilation,
                uniqueTypeNamespace,
                inaccessibleTypes,
                namespaceSegments,
                generatedProvidersByMetadataName,
                objectMemberNames);
        }

        internal bool IsNamespaceSegment(string name) => _namespaceSegments.Contains(name);

        internal bool HasAttributeSuffixCollision(string name, int arity) =>
            _uniqueTypeNamespace.ContainsKey((name + "Attribute", arity));

        internal bool HasInaccessibleType(string name, int arity) =>
            _inaccessibleTypes.Contains((name, arity));

        internal bool IsUniqueInNamespace(string name, int arity, string @namespace) =>
            _uniqueTypeNamespace.TryGetValue((name, arity), out var uniqueNs) &&
            string.Equals(uniqueNs, TypeScopeBlockedNameCollector.NormalizeNamespace(@namespace), StringComparison.Ordinal);

        internal bool TryGetGeneratedProvider(string metadataName, out TypeProvider? provider) =>
            _generatedProvidersByMetadataName.TryGetValue(metadataName, out provider);

        internal HashSet<string> GetCompilationHierarchyMembers(string metadataName, bool includePrivate = true)
        {
            var cacheKey = (metadataName, includePrivate);
            if (_hierarchyMembersCache.TryGetValue(cacheKey, out var members))
            {
                return members;
            }

            members = new HashSet<string>(StringComparer.Ordinal);
            foreach (var symbol in _compilation.GetTypesByMetadataName(metadataName))
            {
                CollectSymbolHierarchyMembers(symbol, members, includePrivate);
            }

            _hierarchyMembersCache.Add(cacheKey, members);
            return members;
        }

        internal HashSet<string> GetCompilationBasePrivateMembers(string metadataName)
        {
            if (_basePrivateMembersCache.TryGetValue(metadataName, out var members))
            {
                return members;
            }

            members = new HashSet<string>(StringComparer.Ordinal);
            foreach (var symbol in _compilation.GetTypesByMetadataName(metadataName))
            {
                CollectSymbolBasePrivateMembers(symbol, members);
            }

            _basePrivateMembersCache.Add(metadataName, members);
            return members;
        }

        internal static string GetFullMetadataName(CSharpType type)
        {
            var clrName = GetNormalizedClrMetadataName(type);
            var ns = TypeScopeBlockedNameCollector.NormalizeNamespace(type.Namespace);
            return string.IsNullOrEmpty(ns) ? clrName : $"{ns}.{clrName}";
        }

        private static string GetNormalizedClrMetadataName(CSharpType type)
        {
            if (type.DeclaringType is null && TypeScopeBlockedNameCollector.IsSimpleAsciiIdentifier(type.Name))
            {
                return type.ClrMetadataName;
            }

            var normalizedName = TypeScopeBlockedNameCollector.NormalizeIdentifier(type.Name);
            var simpleName = type.Arguments.Count > 0 ? $"{normalizedName}`{type.Arguments.Count}" : normalizedName;
            return type.DeclaringType is null
                ? simpleName
                : $"{GetNormalizedClrMetadataName(type.DeclaringType)}+{simpleName}";
        }

        private static bool HasGlobalUsingAliasOrStatic(Compilation compilation)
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
                        (usingDirective.Alias is not null || usingDirective.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)))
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
            HashSet<(string Name, int Arity)> inaccessibleTypes,
            HashSet<string> namespaceSegments)
        {
            string? nsFullName = null;
            if (!ns.IsGlobalNamespace)
            {
                namespaceSegments.Add(ns.Name);
                nsFullName = TypeScopeBlockedNameCollector.NormalizeNamespace(ns.ToDisplayString());
            }

            foreach (var type in ns.GetTypeMembers())
            {
                if (IsTypeAccessible(compilation, type))
                {
                    RecordType(type.Name, type.Arity, nsFullName ?? string.Empty, uniqueTypeNamespace);
                }
                else
                {
                    inaccessibleTypes.Add((type.Name, type.Arity));
                }
            }

            foreach (var childNs in ns.GetNamespaceMembers())
            {
                CollectCompilationSymbols(compilation, childNs, uniqueTypeNamespace, inaccessibleTypes, namespaceSegments);
            }
        }

        private static void CollectGeneratedProviders(
            IReadOnlyList<TypeProvider> providers,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName)
        {
            foreach (var provider in providers)
            {
                RecordProvider(provider, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);
            }
        }

        private static void RecordProvider(
            TypeProvider provider,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName)
        {
            var ns = TypeScopeBlockedNameCollector.NormalizeNamespace(provider.Type.Namespace);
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
                var normalizedName = TypeScopeBlockedNameCollector.NormalizeIdentifier(provider.Type.Name);
                RecordType(normalizedName, provider.Type.Arguments.Count, ns, uniqueTypeNamespace);
            }

            var metadataName = GetFullMetadataName(provider.Type);
            if (!generatedProvidersByMetadataName.ContainsKey(metadataName))
            {
                generatedProvidersByMetadataName[metadataName] = provider;
            }

            foreach (var serialization in provider.SerializationProviders)
            {
                RecordProvider(serialization, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);
            }

            foreach (var nested in provider.NestedTypes)
            {
                RecordProvider(nested, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);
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

        private static void CollectSymbolHierarchyMembers(INamedTypeSymbol? symbol, HashSet<string> blocked, bool includePrivate = false)
        {
            for (var current = symbol; current is not null; current = current.BaseType)
            {
                bool skipPrivate = !includePrivate || !SymbolEqualityComparer.Default.Equals(current, symbol);
                CollectSingleSymbolMembers(current, blocked, skipPrivate);

                if (current.TypeKind == TypeKind.Interface)
                {
                    foreach (var baseInterface in current.AllInterfaces)
                    {
                        CollectSingleSymbolMembers(baseInterface, blocked, skipPrivate: true);
                    }
                }
            }
        }

        private static void CollectSingleSymbolMembers(INamedTypeSymbol symbol, HashSet<string> blocked, bool skipPrivate = false)
        {
            foreach (var typeParam in symbol.TypeParameters)
            {
                blocked.Add(typeParam.Name);
            }

            foreach (var member in symbol.GetMembers())
            {
                if (!member.IsImplicitlyDeclared &&
                    (!skipPrivate || member.DeclaredAccessibility != Accessibility.Private) &&
                    member.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Method or SymbolKind.Event or SymbolKind.NamedType)
                {
                    blocked.Add(member.Name);
                }
            }
        }

        private static void CollectSymbolBasePrivateMembers(INamedTypeSymbol? symbol, HashSet<string> blocked)
        {
            for (var current = symbol; current is not null; current = current.BaseType)
            {
                CollectSingleSymbolPrivateMembers(current, blocked);

                if (current.TypeKind == TypeKind.Interface)
                {
                    foreach (var baseInterface in current.AllInterfaces)
                    {
                        CollectSingleSymbolPrivateMembers(baseInterface, blocked);
                    }
                }
            }
        }

        private static void CollectSingleSymbolPrivateMembers(INamedTypeSymbol symbol, HashSet<string> blocked)
        {
            foreach (var member in symbol.GetMembers())
            {
                if (!member.IsImplicitlyDeclared &&
                    member.DeclaredAccessibility == Accessibility.Private &&
                    member.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Method or SymbolKind.Event or SymbolKind.NamedType)
                {
                    blocked.Add(member.Name);
                }
            }
        }

        private static bool IsTypeAccessible(Compilation compilation, INamedTypeSymbol type)
        {
            if (type.DeclaredAccessibility == Accessibility.Public ||
                SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly))
            {
                return true;
            }

            return type.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal &&
                type.ContainingAssembly is { } containingAssembly &&
                containingAssembly.GivesAccessTo(compilation.Assembly);
        }
    }
}
