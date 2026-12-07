// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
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
    /// type's simple name is unambiguous and not shadowed in the current type scope.
    /// </summary>
    internal sealed class PreWriteNamespaceShortener
    {
        private const string AmbiguousSentinel = "\0";

        private static readonly AsyncLocal<PreWriteNamespaceShortener?> _current = new();

        private readonly Compilation _compilation;
        private readonly Dictionary<(string Name, int Arity), string> _uniqueTypeNamespace;
        private readonly HashSet<string> _namespaceSegments;
        private readonly Dictionary<string, TypeProvider> _generatedProvidersByMetadataName;
        private readonly HashSet<string> _objectMemberNames;
        private readonly ConcurrentDictionary<string, HashSet<string>> _hierarchyMembersCache = new(StringComparer.Ordinal);

        internal static PreWriteNamespaceShortener? Current => _current.Value;

        private PreWriteNamespaceShortener(
            Compilation compilation,
            Dictionary<(string Name, int Arity), string> uniqueTypeNamespace,
            HashSet<string> namespaceSegments,
            Dictionary<string, TypeProvider> generatedProvidersByMetadataName,
            HashSet<string> objectMemberNames)
        {
            _compilation = compilation;
            _uniqueTypeNamespace = uniqueTypeNamespace;
            _namespaceSegments = namespaceSegments;
            _generatedProvidersByMetadataName = generatedProvidersByMetadataName;
            _objectMemberNames = objectMemberNames;
        }

        internal static IDisposable PrepareForGeneration(
            Compilation? compilation,
            IReadOnlyList<TypeProvider> providers)
        {
            var previous = _current.Value;
            if (compilation is null || HasGlobalUsingAliasOrStatic(compilation))
            {
                _current.Value = null;
                return Disposable.Create(() => _current.Value = previous);
            }

            var uniqueTypeNamespace = new Dictionary<(string Name, int Arity), string>();
            var namespaceSegments = new HashSet<string>(StringComparer.Ordinal);
            var generatedProvidersByMetadataName = new Dictionary<string, TypeProvider>(StringComparer.Ordinal);

            CollectCompilationSymbols(compilation, compilation.GlobalNamespace, uniqueTypeNamespace, namespaceSegments);
            CollectGeneratedProviders(providers, uniqueTypeNamespace, namespaceSegments, generatedProvidersByMetadataName);

            var objectMemberNames = new HashSet<string>(StringComparer.Ordinal);
            if (compilation.GetSpecialType(SpecialType.System_Object) is { } objectSymbol)
            {
                CollectSymbolHierarchyMembers(objectSymbol, objectMemberNames);
            }

            _current.Value = new PreWriteNamespaceShortener(
                compilation,
                uniqueTypeNamespace,
                namespaceSegments,
                generatedProvidersByMetadataName,
                objectMemberNames);
            return Disposable.Create(() => _current.Value = previous);
        }

        internal HashSet<string> CollectBlockedNames(TypeProvider provider)
        {
            var blocked = new HashSet<string>(_objectMemberNames, StringComparer.Ordinal);
            var visitedProviders = new HashSet<TypeProvider>(ReferenceEqualityComparer.Instance);
            var visitedMetadataNames = new HashSet<string>(StringComparer.Ordinal);

            var owner = provider.SerializationProviderOwner ?? provider;
            CollectProviderWithHierarchy(owner, blocked, visitedProviders, visitedMetadataNames);
            CollectProviderWithHierarchy(provider, blocked, visitedProviders, visitedMetadataNames);

            for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                CollectProviderWithHierarchy(declaring, blocked, visitedProviders, visitedMetadataNames);
            }

            return blocked;
        }

        internal bool CanShorten(
            CSharpType type,
            string? currentNamespace,
            HashSet<string>? blockedNames,
            CodeWriter writer)
        {
            if (string.IsNullOrEmpty(currentNamespace) ||
                type.DeclaringType is not null ||
                string.IsNullOrEmpty(type.Namespace))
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

            // Avoid CS1614 when both [Foo] and [FooAttribute] exist across imported namespaces.
            if (!name.EndsWith("Attribute", StringComparison.Ordinal) &&
                _uniqueTypeNamespace.ContainsKey((name + "Attribute", type.Arguments.Count)))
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

        private void CollectProviderWithHierarchy(
            TypeProvider? provider,
            HashSet<string> blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<string> visitedMetadataNames)
        {
            if (provider is null || !visitedProviders.Add(provider))
            {
                return;
            }

            if (provider.DeclaringTypeProvider is not null)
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

            foreach (var serialization in provider.SerializationProviders)
            {
                CollectProviderWithHierarchy(serialization, blocked, visitedProviders, visitedMetadataNames);
            }

            foreach (var nested in provider.NestedTypes)
            {
                blocked.Add(nested.Type.Name);
                CollectProviderWithHierarchy(nested, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.CustomCodeView is { } customView)
            {
                CollectProviderWithHierarchy(customView, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.BaseTypeProvider is { } baseProvider)
            {
                CollectProviderWithHierarchy(baseProvider, blocked, visitedProviders, visitedMetadataNames);
            }

            CollectTypeHierarchyMembers(provider.Type, blocked, visitedProviders, visitedMetadataNames);
        }

        private void CollectTypeHierarchyMembers(
            CSharpType type,
            HashSet<string> blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<string> visitedMetadataNames)
        {
            var current = type;
            while (current is not null)
            {
                var metadataName = GetFullMetadataName(current);
                if (!visitedMetadataNames.Add(metadataName))
                {
                    current = current.BaseType;
                    continue;
                }

                if (_generatedProvidersByMetadataName.TryGetValue(metadataName, out var generatedProvider))
                {
                    CollectProviderWithHierarchy(generatedProvider, blocked, visitedProviders, visitedMetadataNames);
                }

                var cached = _hierarchyMembersCache.GetOrAdd(metadataName, name =>
                {
                    var members = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var symbol in _compilation.GetTypesByMetadataName(name))
                    {
                        if (IsTypeAccessible(_compilation, symbol))
                        {
                            CollectSymbolHierarchyMembers(symbol, members);
                        }
                    }
                    return members;
                });

                blocked.UnionWith(cached);
                current = current.BaseType;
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

        private static string GetFullMetadataName(CSharpType type)
        {
            var clrName = type.ClrMetadataName;
            return string.IsNullOrEmpty(type.Namespace) ? clrName : $"{type.Namespace}.{clrName}";
        }
    }
}
