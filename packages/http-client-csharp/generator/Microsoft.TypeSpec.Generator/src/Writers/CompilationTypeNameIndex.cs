// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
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
        private readonly HashSet<string> _namespaceSegments;
        private readonly Dictionary<string, TypeProvider> _generatedProvidersByMetadataName;
        private readonly ConcurrentDictionary<string, TypeScopeBlockedNames> _hierarchyMembersCache = new(StringComparer.Ordinal);

        internal TypeScopeBlockedNames ObjectMemberNames { get; }

        private CompilationTypeNameIndex(
            Compilation compilation,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName,
            TypeScopeBlockedNames objectMemberNames)
        {
            _compilation = compilation;
            _uniqueTypeNamespace = uniqueTypeNamespace;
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
            var namespaceSegments = new HashSet<string>(StringComparer.Ordinal);
            var generatedProvidersByMetadataName = new Dictionary<string, TypeProvider>(StringComparer.Ordinal);

            CollectCompilationSymbols(compilation, compilation.GlobalNamespace, uniqueTypeNamespace, namespaceSegments);
            CollectGeneratedProviders(providers, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);

            var objectMemberNames = TypeScopeBlockedNames.CreateEmpty();
            if (compilation.GetSpecialType(SpecialType.System_Object) is { } objectSymbol)
            {
                CollectSymbolHierarchyMembers(objectSymbol, objectMemberNames);
            }

            return new CompilationTypeNameIndex(
                compilation,
                uniqueTypeNamespace,
                namespaceSegments,
                generatedProvidersByMetadataName,
                objectMemberNames);
        }

        internal bool IsNamespaceSegment(string name) => _namespaceSegments.Contains(name);

        internal bool HasAttributeSuffixCollision(string name, int arity) =>
            _uniqueTypeNamespace.ContainsKey((name + "Attribute", arity));

        internal bool IsUniqueInNamespace(string name, int arity, string @namespace) =>
            _uniqueTypeNamespace.TryGetValue((name, arity), out var uniqueNs) &&
            string.Equals(uniqueNs, @namespace, StringComparison.Ordinal);

        internal bool TryGetGeneratedProvider(string metadataName, out TypeProvider? provider) =>
            _generatedProvidersByMetadataName.TryGetValue(metadataName, out provider);

        internal TypeScopeBlockedNames GetCompilationHierarchyMembers(string metadataName) =>
            _hierarchyMembersCache.GetOrAdd(metadataName, name =>
            {
                var members = TypeScopeBlockedNames.CreateEmpty();
                foreach (var symbol in _compilation.GetTypesByMetadataName(name))
                {
                    if (IsTypeAccessible(_compilation, symbol))
                    {
                        CollectSymbolHierarchyMembers(symbol, members);
                    }
                }
                return members;
            });

        internal static string GetFullMetadataName(CSharpType type)
        {
            var clrName = type.ClrMetadataName;
            return string.IsNullOrEmpty(type.Namespace) ? clrName : $"{type.Namespace}.{clrName}";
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
                if (IsTypeAccessible(compilation, type))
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
            HashSet<string> namespaceSegments,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName)
        {
            foreach (var provider in providers)
            {
                RecordProvider(provider, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);
                foreach (var serialization in provider.SerializationProviders)
                {
                    RecordProvider(serialization, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);
                }
            }
        }

        private static void RecordProvider(
            TypeProvider provider,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName)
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

            var metadataName = GetFullMetadataName(provider.Type);
            if (!generatedProvidersByMetadataName.ContainsKey(metadataName))
            {
                generatedProvidersByMetadataName[metadataName] = provider;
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

        private static void CollectSymbolHierarchyMembers(INamedTypeSymbol? symbol, TypeScopeBlockedNames blocked)
        {
            for (var current = symbol; current is not null; current = current.BaseType)
            {
                CollectSingleSymbolMembers(current, blocked);

                if (current.TypeKind == TypeKind.Interface)
                {
                    foreach (var baseInterface in current.AllInterfaces)
                    {
                        CollectSingleSymbolMembers(baseInterface, blocked);
                    }
                }
            }
        }

        private static void CollectSingleSymbolMembers(INamedTypeSymbol symbol, TypeScopeBlockedNames blocked)
        {
            foreach (var typeParam in symbol.TypeParameters)
            {
                blocked.TypeNames.Add(typeParam.Name);
            }

            foreach (var member in symbol.GetMembers())
            {
                if (member.IsImplicitlyDeclared)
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
