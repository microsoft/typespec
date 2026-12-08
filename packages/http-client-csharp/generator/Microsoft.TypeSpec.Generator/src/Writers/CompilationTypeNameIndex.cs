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
        private readonly Dictionary<string, TypeScopeBlockedNames> _hierarchyMembersCache = new(StringComparer.Ordinal);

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

            var prefix = currentNamespace;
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

        internal bool TryGetRelativeNamespaceQualifier(
            string targetNamespace,
            string? currentNamespace,
            out string qualifier,
            out string firstSegment)
        {
            qualifier = string.Empty;
            firstSegment = string.Empty;
            if (string.IsNullOrEmpty(currentNamespace) || string.IsNullOrEmpty(targetNamespace))
            {
                return false;
            }

            if (targetNamespace.IndexOf('.') < 0)
            {
                if (Utilities.StringExtensions.IsCSharpKeyword(targetNamespace))
                {
                    return false;
                }

                var isEnclosingRoot =
                    string.Equals(currentNamespace, targetNamespace, StringComparison.Ordinal) ||
                    (currentNamespace.Length > targetNamespace.Length &&
                     currentNamespace.StartsWith(targetNamespace, StringComparison.Ordinal) &&
                     currentNamespace[targetNamespace.Length] == '.');
                if (!isEnclosingRoot)
                {
                    return false;
                }

                var topPrefix = currentNamespace;
                while (true)
                {
                    if (HasTypeInNamespace(targetNamespace, 0, topPrefix) ||
                        _allNamespaces.Contains($"{topPrefix}.{targetNamespace}"))
                    {
                        return false;
                    }

                    var dot = topPrefix.LastIndexOf('.');
                    if (dot < 0)
                    {
                        qualifier = targetNamespace;
                        firstSegment = targetNamespace;
                        return true;
                    }

                    topPrefix = topPrefix.Substring(0, dot);
                }
            }

            // Walk enclosing prefixes of currentNamespace from innermost to outermost.
            // Find the closest enclosing prefix that is a strict parent of targetNamespace
            // (e.g., targetNamespace = A.B.Models.Channels from currentNamespace = A.B -> Models.Channels).
            var prefix = currentNamespace;
            while (true)
            {
                if (targetNamespace.Length > prefix.Length + 1 &&
                    targetNamespace.StartsWith(prefix, StringComparison.Ordinal) &&
                    targetNamespace[prefix.Length] == '.')
                {
                    var relative = targetNamespace.Substring(prefix.Length + 1);
                    var nextDot = relative.IndexOf('.');
                    var leading = nextDot < 0 ? relative : relative.Substring(0, nextDot);
                    if (Utilities.StringExtensions.IsCSharpKeyword(leading))
                    {
                        return false;
                    }

                    var check = currentNamespace;
                    while (true)
                    {
                        if (HasTypeInNamespace(leading, 0, check))
                        {
                            return false;
                        }

                        if (string.Equals(check, prefix, StringComparison.Ordinal))
                        {
                            qualifier = relative;
                            firstSegment = leading;
                            return true;
                        }

                        if (_allNamespaces.Contains($"{check}.{leading}"))
                        {
                            return false;
                        }

                        var innerDot = check.LastIndexOf('.');
                        if (innerDot < 0)
                        {
                            return false;
                        }

                        check = check.Substring(0, innerDot);
                    }
                }

                var dot = prefix.LastIndexOf('.');
                if (dot < 0)
                {
                    break;
                }

                prefix = prefix.Substring(0, dot);
            }

            // Fallback: strip `global::` using the full targetNamespace when its root segment
            // (e.g., `System` in `System.Buffers.OperationStatus`) is not shadowed in any enclosing namespace.
            var firstDot = targetNamespace.IndexOf('.');
            var rootSegment = firstDot < 0 ? targetNamespace : targetNamespace.Substring(0, firstDot);
            if (Utilities.StringExtensions.IsCSharpKeyword(rootSegment))
            {
                return false;
            }

            var rootCheck = currentNamespace;
            while (true)
            {
                if (HasTypeInNamespace(rootSegment, 0, rootCheck) ||
                    _allNamespaces.Contains($"{rootCheck}.{rootSegment}"))
                {
                    return false;
                }

                var dot = rootCheck.LastIndexOf('.');
                if (dot < 0)
                {
                    qualifier = targetNamespace;
                    firstSegment = rootSegment;
                    return true;
                }

                rootCheck = rootCheck.Substring(0, dot);
            }
        }

        private bool HasTypeInNamespace(string name, int arity, string @namespace)
        {
            if (_uniqueTypeNamespace.TryGetValue((name, arity), out var uniqueNs))
            {
                if (string.Equals(uniqueNs, @namespace, StringComparison.Ordinal))
                {
                    return true;
                }

                if (string.Equals(uniqueNs, AmbiguousSentinel, StringComparison.Ordinal) &&
                    _multiNamespaceTypes.TryGetValue((name, arity), out var set))
                {
                    return set.Contains(@namespace);
                }
            }

            return false;
        }

        internal bool HasAttributeSuffixCollision(string name, int arity) =>
            _attributeTypes.Contains((name, arity)) &&
            _attributeTypes.Contains((name + "Attribute", arity));

        internal bool IsUniqueInNamespace(string name, int arity, string @namespace) =>
            _uniqueTypeNamespace.TryGetValue((name, arity), out var uniqueNs) &&
            string.Equals(uniqueNs, @namespace, StringComparison.Ordinal);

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
                !namespaces.Contains(targetNamespace))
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

                if (usingNamespaces.Contains(ns) ||
                    _globalUsingNamespaces.Contains(ns) ||
                    IsEnclosingNamespace(ns, currentNamespace))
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

        internal TypeScopeBlockedNames GetCompilationHierarchyMembers(string metadataName)
        {
            if (_hierarchyMembersCache.TryGetValue(metadataName, out var members))
            {
                return members;
            }

            members = TypeScopeBlockedNames.CreateEmpty();
            foreach (var symbol in _compilation.GetTypesByMetadataName(metadataName))
            {
                CollectSymbolHierarchyMembers(symbol, members);
            }

            _hierarchyMembersCache.Add(metadataName, members);
            return members;
        }

        internal static string GetFullMetadataName(CSharpType type)
        {
            var clrName = type.ClrMetadataName;
            return string.IsNullOrEmpty(type.Namespace) ? clrName : $"{type.Namespace}.{clrName}";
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
                        globalUsingNamespaces.Add(nsName);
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
                nsFullName = ns.ToDisplayString();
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
            var ns = provider.Type.Namespace;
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
                RecordType(provider.Type.Name, provider.Type.Arguments.Count, ns, uniqueTypeNamespace, multiNamespaceTypes);
                if (IsAttributeProvider(provider))
                {
                    attributeTypes.Add((provider.Type.Name, provider.Type.Arguments.Count));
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
                else if (member is IPropertySymbol prop &&
                    prop.Type is INamedTypeSymbol propType &&
                    propType.ContainingType is null &&
                    propType.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T &&
                    string.Equals(propType.Name, prop.Name, StringComparison.Ordinal))
                {
                    blocked.AddColorColorProperty(prop.Name, GetSymbolFullMetadataName(propType));
                }
                else if (member.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Method or SymbolKind.Event)
                {
                    blocked.AddNonColorColorValue(member.Name);
                }
            }
        }

        private static string GetSymbolFullMetadataName(INamedTypeSymbol symbol)
        {
            var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } cns
                ? cns.ToDisplayString()
                : string.Empty;
            var name = symbol.Arity > 0 ? $"{symbol.Name}`{symbol.Arity}" : symbol.Name;
            return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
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
