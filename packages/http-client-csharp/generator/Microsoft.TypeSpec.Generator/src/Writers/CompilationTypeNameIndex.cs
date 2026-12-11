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
        private readonly Dictionary<(string Name, int Arity), HashSet<string>> _multiNamespaceTypes;
        private readonly HashSet<(string Name, int Arity)> _attributeTypes;
        private readonly HashSet<string> _globalUsingNamespaces;
        private readonly HashSet<string> _allNamespaces;
        private readonly Dictionary<string, TypeProvider> _generatedProvidersByMetadataName;
        // Writers in a generation session access this lazy cache sequentially.
        private readonly Dictionary<(string MetadataName, bool IncludePrivate), TypeScopeBlockedNames> _hierarchyMembersCache = new();

        internal TypeScopeBlockedNames ObjectMemberNames { get; }

        private CompilationTypeNameIndex(
            Compilation compilation,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            Dictionary<(string Name, int Arity), HashSet<string>> multiNamespaceTypes,
            HashSet<(string Name, int Arity)> attributeTypes,
            HashSet<string> globalUsingNamespaces,
            HashSet<string> allNamespaces,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName,
            TypeScopeBlockedNames objectMemberNames)
        {
            _compilation = compilation;
            _uniqueTypeNamespace = uniqueTypeNamespace;
            _multiNamespaceTypes = multiNamespaceTypes;
            _attributeTypes = attributeTypes;
            _globalUsingNamespaces = globalUsingNamespaces;
            _allNamespaces = allNamespaces;
            _generatedProvidersByMetadataName = generatedProvidersByMetadataName;
            ObjectMemberNames = objectMemberNames;
        }

        internal static CompilationTypeNameIndex? TryBuild(
            Compilation? compilation,
            IReadOnlyList<TypeProvider> providers)
        {
            if (compilation is null || !TryCollectGlobalUsings(compilation, out var globalUsingNamespaces))
            {
                return null;
            }

            var uniqueTypeNamespace = new Dictionary<(string Name, int Arity), string>();
            var multiNamespaceTypes = new Dictionary<(string Name, int Arity), HashSet<string>>();
            var attributeTypes = new HashSet<(string Name, int Arity)>();
            var allNamespaces = new HashSet<string>(StringComparer.Ordinal);
            var generatedProvidersByMetadataName = new Dictionary<string, TypeProvider>(StringComparer.Ordinal);
            var systemAttribute = compilation.GetTypeByMetadataName("System.Attribute");

            CollectCompilationSymbols(compilation, compilation.GlobalNamespace, systemAttribute, uniqueTypeNamespace, multiNamespaceTypes, attributeTypes, allNamespaces);
            CollectGeneratedProviders(providers, uniqueTypeNamespace, multiNamespaceTypes, attributeTypes, allNamespaces, generatedProvidersByMetadataName);

            var objectMemberNames = TypeScopeBlockedNames.CreateEmpty();
            if (compilation.GetSpecialType(SpecialType.System_Object) is { } objectSymbol)
            {
                CollectSymbolHierarchyMembers(objectSymbol, objectMemberNames);
            }

            return new CompilationTypeNameIndex(
                compilation,
                uniqueTypeNamespace,
                multiNamespaceTypes,
                attributeTypes,
                globalUsingNamespaces,
                allNamespaces,
                generatedProvidersByMetadataName,
                objectMemberNames);
        }

        internal bool HasNamespaceCollisionInScope(string name, string? currentNamespace)
        {
            if (_allNamespaces.Contains(name))
            {
                return true;
            }

            if (string.IsNullOrEmpty(currentNamespace))
            {
                return false;
            }

            var prefix = TypeScopeBlockedNameCollector.NormalizeNamespace(currentNamespace);
            while (true)
            {
                if (_allNamespaces.Contains($"{prefix}.{name}"))
                {
                    return true;
                }

                var dot = prefix.LastIndexOf('.');
                if (dot < 0)
                {
                    return false;
                }

                prefix = prefix.Substring(0, dot);
            }
        }

        internal bool HasAttributeSuffixCollision(string name, int arity) =>
            _attributeTypes.Contains((name, arity)) &&
            _attributeTypes.Contains((name + "Attribute", arity));

        internal bool IsUniqueInNamespace(string name, int arity, string @namespace) =>
            _uniqueTypeNamespace.TryGetValue((name, arity), out var uniqueNs) &&
            string.Equals(uniqueNs, TypeScopeBlockedNameCollector.NormalizeNamespace(@namespace), StringComparison.Ordinal);

        internal bool ContainsTypeName(string name, int arity) =>
            _uniqueTypeNamespace.ContainsKey((name, arity));

        internal bool CanOptimisticallyShortenMultiNamespace(
            string name,
            int arity,
            string targetNamespace,
            string? currentNamespace,
            HashSet<string> usingNamespaces)
        {
            if (!_multiNamespaceTypes.TryGetValue((name, arity), out var namespaces) ||
                !namespaces.Contains(TypeScopeBlockedNameCollector.NormalizeNamespace(targetNamespace)))
            {
                return false;
            }

            return !HasCollidingNamespaceInScope(name, arity, targetNamespace, currentNamespace, usingNamespaces);
        }

        internal bool HasCollidingNamespaceInScope(
            string name,
            int arity,
            string targetNamespace,
            string? currentNamespace,
            HashSet<string> usingNamespaces)
        {
            if (!_multiNamespaceTypes.TryGetValue((name, arity), out var namespaces))
            {
                return false;
            }

            targetNamespace = TypeScopeBlockedNameCollector.NormalizeNamespace(targetNamespace);
            currentNamespace = TypeScopeBlockedNameCollector.NormalizeNamespace(currentNamespace);
            var targetIsEnclosing = IsEnclosingNamespace(targetNamespace, currentNamespace);
            foreach (var ns in namespaces)
            {
                if (string.Equals(ns, targetNamespace, StringComparison.Ordinal))
                {
                    continue;
                }

                // Per ECMA-334 §7.8, an enclosing namespace beats outer enclosing namespaces and using directives;
                // only a strictly more-inner enclosing namespace can shadow it.
                if (targetIsEnclosing)
                {
                    if (IsEnclosingNamespace(ns, currentNamespace) && ns.Length > targetNamespace.Length)
                    {
                        return true;
                    }

                    continue;
                }

                if (ContainsNormalizedNamespace(usingNamespaces, ns) ||
                    _globalUsingNamespaces.Contains(ns) ||
                    IsEnclosingNamespace(ns, currentNamespace))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsNormalizedNamespace(HashSet<string> namespaces, string targetNamespace)
        {
            if (namespaces.Contains(targetNamespace))
            {
                return true;
            }

            foreach (var ns in namespaces)
            {
                if (string.Equals(TypeScopeBlockedNameCollector.NormalizeNamespace(ns), targetNamespace, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsEnclosingNamespace(string candidateNamespace, string? currentNamespace)
        {
            if (string.IsNullOrEmpty(currentNamespace) || string.IsNullOrEmpty(candidateNamespace))
            {
                return false;
            }

            if (string.Equals(candidateNamespace, currentNamespace, StringComparison.Ordinal))
            {
                return true;
            }

            return currentNamespace.Length > candidateNamespace.Length &&
                currentNamespace.StartsWith(candidateNamespace, StringComparison.Ordinal) &&
                currentNamespace[candidateNamespace.Length] == '.';
        }

        internal bool TryGetGeneratedProvider(string metadataName, out TypeProvider? provider) =>
            _generatedProvidersByMetadataName.TryGetValue(metadataName, out provider);

        internal TypeScopeBlockedNames GetCompilationHierarchyMembers(string metadataName, bool includePrivate = true)
        {
            var cacheKey = (metadataName, includePrivate);
            if (_hierarchyMembersCache.TryGetValue(cacheKey, out var members))
            {
                return members;
            }

            members = TypeScopeBlockedNames.CreateEmpty();
            foreach (var symbol in _compilation.GetTypesByMetadataName(metadataName))
            {
                CollectSymbolHierarchyMembers(symbol, members, includePrivate);
            }

            _hierarchyMembersCache.Add(cacheKey, members);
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

        private static bool TryCollectGlobalUsings(Compilation compilation, out HashSet<string> globalUsingNamespaces)
        {
            globalUsingNamespaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (tree.GetRoot() is not CompilationUnitSyntax root)
                {
                    continue;
                }

                foreach (var usingDirective in root.Usings)
                {
                    if (!usingDirective.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                    {
                        continue;
                    }

                    if (usingDirective.Alias is not null || usingDirective.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                    {
                        return false;
                    }

                    if (usingDirective.Name?.ToString() is { Length: > 0 } nsName)
                    {
                        globalUsingNamespaces.Add(TypeScopeBlockedNameCollector.NormalizeNamespace(nsName));
                    }
                }
            }

            return true;
        }

        private static void CollectCompilationSymbols(
            Compilation compilation,
            INamespaceSymbol ns,
            INamedTypeSymbol? systemAttribute,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            Dictionary<(string Name, int Arity), HashSet<string>> multiNamespaceTypes,
            HashSet<(string Name, int Arity)> attributeTypes,
            HashSet<string> allNamespaces)
        {
            string? nsFullName = null;
            if (!ns.IsGlobalNamespace)
            {
                nsFullName = TypeScopeBlockedNameCollector.NormalizeNamespace(ns.ToDisplayString());
                allNamespaces.Add(nsFullName);
            }

            foreach (var type in ns.GetTypeMembers())
            {
                if (IsTypeAccessible(compilation, type))
                {
                    RecordType(type.Name, type.Arity, nsFullName ?? string.Empty, uniqueTypeNamespace, multiNamespaceTypes);
                    if (IsAttributeSymbol(type, systemAttribute))
                    {
                        attributeTypes.Add((type.Name, type.Arity));
                    }
                }
            }

            foreach (var childNs in ns.GetNamespaceMembers())
            {
                CollectCompilationSymbols(compilation, childNs, systemAttribute, uniqueTypeNamespace, multiNamespaceTypes, attributeTypes, allNamespaces);
            }
        }

        private static bool IsAttributeSymbol(INamedTypeSymbol symbol, INamedTypeSymbol? systemAttribute)
        {
            if (systemAttribute is null)
            {
                return false;
            }

            for (var current = symbol.BaseType; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current, systemAttribute))
                {
                    return true;
                }
            }

            return false;
        }

        private static void CollectGeneratedProviders(
            IReadOnlyList<TypeProvider> providers,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            Dictionary<(string Name, int Arity), HashSet<string>> multiNamespaceTypes,
            HashSet<(string Name, int Arity)> attributeTypes,
            HashSet<string> allNamespaces,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName)
        {
            foreach (var provider in providers)
            {
                RecordProvider(provider, uniqueTypeNamespace, multiNamespaceTypes, attributeTypes, allNamespaces, generatedProvidersByMetadataName);
                foreach (var serialization in provider.SerializationProviders)
                {
                    RecordProvider(serialization, uniqueTypeNamespace, multiNamespaceTypes, attributeTypes, allNamespaces, generatedProvidersByMetadataName);
                }
            }
        }

        private static void RecordProvider(
            TypeProvider provider,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            Dictionary<(string Name, int Arity), HashSet<string>> multiNamespaceTypes,
            HashSet<(string Name, int Arity)> attributeTypes,
            HashSet<string> allNamespaces,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName)
        {
            var ns = TypeScopeBlockedNameCollector.NormalizeNamespace(provider.Type.Namespace);
            if (!string.IsNullOrEmpty(ns))
            {
                var prefix = ns;
                while (true)
                {
                    allNamespaces.Add(prefix);
                    var dot = prefix.LastIndexOf('.');
                    if (dot < 0)
                    {
                        break;
                    }
                    prefix = prefix.Substring(0, dot);
                }
            }

            if (provider.DeclaringTypeProvider is null)
            {
                var normalizedName = TypeScopeBlockedNameCollector.NormalizeIdentifier(provider.Type.Name);
                RecordType(normalizedName, provider.Type.Arguments.Count, ns, uniqueTypeNamespace, multiNamespaceTypes);
                if (IsAttributeProvider(provider))
                {
                    attributeTypes.Add((normalizedName, provider.Type.Arguments.Count));
                }
            }

            var metadataName = GetFullMetadataName(provider.Type);
            if (!generatedProvidersByMetadataName.ContainsKey(metadataName))
            {
                generatedProvidersByMetadataName[metadataName] = provider;
            }

            foreach (var serialization in provider.SerializationProviders)
            {
                RecordProvider(serialization, uniqueTypeNamespace, multiNamespaceTypes, attributeTypes, allNamespaces, generatedProvidersByMetadataName);
            }

            foreach (var nested in provider.NestedTypes)
            {
                RecordProvider(nested, uniqueTypeNamespace, multiNamespaceTypes, attributeTypes, allNamespaces, generatedProvidersByMetadataName);
            }
        }

        private static bool IsAttributeProvider(TypeProvider provider)
        {
            for (var current = provider.Type.BaseType; current is not null; current = current.BaseType)
            {
                if (string.Equals(current.Namespace, "System", StringComparison.Ordinal) &&
                    string.Equals(current.Name, "Attribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RecordType(
            string name,
            int arity,
            string nsFullName,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            Dictionary<(string Name, int Arity), HashSet<string>> multiNamespaceTypes)
        {
            var key = (name, arity);
            if (uniqueTypeNamespace.TryGetValue(key, out var existing))
            {
                if (!string.Equals(existing, nsFullName, StringComparison.Ordinal))
                {
                    if (!multiNamespaceTypes.TryGetValue(key, out var set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        if (!string.Equals(existing, AmbiguousSentinel, StringComparison.Ordinal))
                        {
                            set.Add(existing);
                        }
                        multiNamespaceTypes[key] = set;
                    }
                    set.Add(nsFullName);
                    uniqueTypeNamespace[key] = AmbiguousSentinel;
                }
            }
            else
            {
                uniqueTypeNamespace[key] = nsFullName;
            }
        }

        private static void CollectSymbolHierarchyMembers(INamedTypeSymbol? symbol, TypeScopeBlockedNames blocked, bool includePrivate = false)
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

        private static void CollectSingleSymbolMembers(INamedTypeSymbol symbol, TypeScopeBlockedNames blocked, bool skipPrivate = false)
        {
            foreach (var typeParam in symbol.TypeParameters)
            {
                blocked.TypeNames.Add(typeParam.Name);
            }

            foreach (var member in symbol.GetMembers())
            {
                if (member.IsImplicitlyDeclared || (skipPrivate && member.DeclaredAccessibility == Accessibility.Private))
                {
                    continue;
                }

                if (member.Kind == SymbolKind.NamedType)
                {
                    blocked.TypeNames.Add(member.Name);
                }
                else if (member.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Method or SymbolKind.Event)
                {
                    blocked.ValueNames.Add(member.Name);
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
