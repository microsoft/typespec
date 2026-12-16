// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;

namespace Microsoft.TypeSpec.Generator
{
    /// <summary>
    /// Collects identifier names declared on or inherited by a <see cref="TypeProvider"/>
    /// (members, parameters, type parameters, nested types, custom views, local declarations,
    /// and base hierarchies) that could shadow an unqualified type name inside that type's scope.
    /// </summary>
    internal static class TypeScopeBlockedNameCollector
    {
        internal static HashSet<string> Collect(TypeProvider provider, CompilationTypeNameIndex index)
        {
            var blocked = new HashSet<string>(index.ObjectMemberNames, StringComparer.Ordinal);
            var visitedProviders = new HashSet<TypeProvider>(ReferenceEqualityComparer.Instance);
            var visitedMetadataNames = new HashSet<(string MetadataName, bool IncludePrivate)>();

            var owner = provider.SerializationProviderOwner ?? provider;
            CollectProviderWithHierarchy(owner, index, blocked, visitedProviders, visitedMetadataNames);

            for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                CollectProviderWithHierarchy(declaring, index, blocked, visitedProviders, visitedMetadataNames);
            }

            CollectDeclarationsByDryRun(provider, blocked);

            return blocked;
        }

        internal static HashSet<string>? CollectCrefBasePrivateNames(TypeProvider provider, CompilationTypeNameIndex index)
        {
            HashSet<string>? blocked = null;
            HashSet<TypeProvider>? visitedProviders = null;
            HashSet<string>? visitedMetadataNames = null;

            var owner = provider.SerializationProviderOwner ?? provider;
            CollectProviderCrefBasePrivateNames(owner, index, ref blocked, ref visitedProviders, ref visitedMetadataNames);

            for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                CollectProviderCrefBasePrivateNames(declaring, index, ref blocked, ref visitedProviders, ref visitedMetadataNames);
            }

            return blocked;
        }

        private static void CollectProviderCrefBasePrivateNames(
            TypeProvider? provider,
            CompilationTypeNameIndex index,
            ref HashSet<string>? blocked,
            ref HashSet<TypeProvider>? visitedProviders,
            ref HashSet<string>? visitedMetadataNames)
        {
            if (provider is null)
            {
                return;
            }

            visitedProviders ??= new HashSet<TypeProvider>(ReferenceEqualityComparer.Instance);
            if (!visitedProviders.Add(provider))
            {
                return;
            }

            CollectBasePrivateHierarchyMembers(provider.Type.BaseType, index, ref blocked, ref visitedMetadataNames);
            if (provider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Interface))
            {
                foreach (var implemented in provider.Implements)
                {
                    CollectBasePrivateHierarchyMembers(implemented, index, ref blocked, ref visitedMetadataNames);
                }
            }

            foreach (var serialization in provider.SerializationProviders)
            {
                CollectProviderCrefBasePrivateNames(serialization, index, ref blocked, ref visitedProviders, ref visitedMetadataNames);
            }

            foreach (var nested in provider.NestedTypes)
            {
                CollectProviderCrefBasePrivateNames(nested, index, ref blocked, ref visitedProviders, ref visitedMetadataNames);
            }

            if (provider.CustomCodeView is { } customView)
            {
                CollectProviderCrefBasePrivateNames(customView, index, ref blocked, ref visitedProviders, ref visitedMetadataNames);
            }

            if (provider.BaseTypeProvider is { } baseProvider)
            {
                CollectProviderCrefBasePrivateNames(baseProvider, index, ref blocked, ref visitedProviders, ref visitedMetadataNames);
            }
        }

        private static void CollectBasePrivateHierarchyMembers(
            CSharpType? baseType,
            CompilationTypeNameIndex index,
            ref HashSet<string>? blocked,
            ref HashSet<string>? visitedMetadataNames)
        {
            for (var current = baseType; current is not null; current = current.BaseType)
            {
                var metadataName = CompilationTypeNameIndex.GetFullMetadataName(current);
                visitedMetadataNames ??= new HashSet<string>(StringComparer.Ordinal);
                if (!visitedMetadataNames.Add(metadataName))
                {
                    continue;
                }

                var privateMembers = index.GetCompilationBasePrivateMembers(metadataName);
                if (privateMembers.Count > 0)
                {
                    blocked ??= new HashSet<string>(StringComparer.Ordinal);
                    blocked.UnionWith(privateMembers);
                }
            }
        }

        private static void CollectProviderWithHierarchy(
            TypeProvider? provider,
            CompilationTypeNameIndex index,
            HashSet<string> blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<(string MetadataName, bool IncludePrivate)> visitedMetadataNames)
        {
            if (provider is null || !visitedProviders.Add(provider))
            {
                return;
            }

            CollectDeclaredMemberNames(provider, blocked);

            foreach (var serialization in provider.SerializationProviders)
            {
                CollectProviderWithHierarchy(serialization, index, blocked, visitedProviders, visitedMetadataNames);
            }

            foreach (var nested in provider.NestedTypes)
            {
                AddBlockedName(nested.Type.Name, blocked);
                CollectProviderWithHierarchy(nested, index, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.CustomCodeView is { } customView)
            {
                CollectProviderWithHierarchy(customView, index, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.BaseTypeProvider is { } baseProvider)
            {
                CollectProviderWithHierarchy(baseProvider, index, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Interface))
            {
                foreach (var implemented in provider.Implements)
                {
                    CollectTypeHierarchyMembers(implemented, index, blocked, visitedProviders, visitedMetadataNames, includePrivateForSelf: false);
                }
            }

            CollectTypeHierarchyMembers(provider.Type, index, blocked, visitedProviders, visitedMetadataNames, includePrivateForSelf: true);
        }

        private static void CollectDeclaredMemberNames(TypeProvider provider, HashSet<string> blocked)
        {
            if (provider.DeclaringTypeProvider is not null || provider.Type.Arguments.Count > 0)
            {
                AddBlockedName(provider.Type.Name, blocked);
            }

            foreach (var typeArg in provider.Type.Arguments)
            {
                AddBlockedName(typeArg.Name, blocked);
            }

            if (provider is NamedTypeSymbolProvider)
            {
                foreach (var field in provider.Fields)
                {
                    AddBlockedName(field.Name, blocked);
                }
            }
            else if (provider.Fields.Count > 0)
            {
                CollectFieldNames(provider, blocked);
            }

            foreach (var property in provider.Properties)
            {
                AddBlockedName(property.Name, blocked);
            }

            foreach (var ctor in provider.Constructors)
            {
                foreach (var param in ctor.Signature.Parameters)
                {
                    AddBlockedName(param.Name, blocked);
                }
            }

            foreach (var method in provider.Methods)
            {
                if (!method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Operator))
                {
                    AddBlockedName(method.Signature.Name, blocked);
                }
                foreach (var param in method.Signature.Parameters)
                {
                    AddBlockedName(param.Name, blocked);
                }
                if (method.Signature.GenericArguments is { } genericArgs)
                {
                    foreach (var genericArg in genericArgs)
                    {
                        AddBlockedName(genericArg.Name, blocked);
                    }
                }
            }
        }

        private static void CollectFieldNames(TypeProvider provider, HashSet<string> blocked)
        {
            using var dryRun = new CodeWriter(blocked);
            if (provider.DeclaringTypeProvider is not null)
            {
                var declaringChain = BuildDeclaringChain(provider);
                DryRunWithEnclosingScopes(dryRun, declaringChain, declaringChain.Count - 1, provider, fieldsOnly: true);
            }
            else
            {
                DryRunProviderFields(dryRun, provider);
            }
        }

        private static void CollectDeclarationsByDryRun(TypeProvider provider, HashSet<string> blocked)
        {
            using var dryRun = new CodeWriter(blocked);
            if (provider.DeclaringTypeProvider is not null)
            {
                var declaringChain = BuildDeclaringChain(provider);
                DryRunWithEnclosingScopes(dryRun, declaringChain, declaringChain.Count - 1, provider, fieldsOnly: false);
            }
            else
            {
                DryRunProviderBody(dryRun, provider);
            }
        }

        private static List<TypeProvider> BuildDeclaringChain(TypeProvider provider)
        {
            var declaringChain = new List<TypeProvider>();
            for (var declaring = provider.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                declaringChain.Add(declaring);
            }

            return declaringChain;
        }

        private static void DryRunWithEnclosingScopes(
            CodeWriter dryRun,
            List<TypeProvider> declaringChain,
            int index,
            TypeProvider target,
            bool fieldsOnly)
        {
            if (index < 0)
            {
                if (fieldsOnly)
                {
                    DryRunProviderFields(dryRun, target);
                }
                else
                {
                    DryRunProviderBody(dryRun, target);
                }
                return;
            }

            using (dryRun.Scope())
            {
                var enclosing = declaringChain[index];
                if (enclosing is not NamedTypeSymbolProvider)
                {
                    DryRunProviderMembers(dryRun, enclosing);
                }

                DryRunWithEnclosingScopes(dryRun, declaringChain, index - 1, target, fieldsOnly);
            }
        }

        private static void DryRunProviderFields(CodeWriter dryRun, TypeProvider provider)
        {
            using (dryRun.Scope())
            {
                foreach (var field in provider.Fields)
                {
                    dryRun.WriteField(field);
                }
            }
        }

        private static void DryRunProviderMembers(CodeWriter dryRun, TypeProvider provider)
        {
            foreach (var field in provider.Fields)
            {
                dryRun.WriteField(field);
            }

            foreach (var ctor in provider.Constructors)
            {
                dryRun.WriteConstructor(ctor);
            }

            foreach (var property in provider.Properties)
            {
                dryRun.WriteProperty(property);
            }

            foreach (var method in provider.Methods)
            {
                dryRun.WriteMethod(method);
            }
        }

        private static void DryRunProviderBody(CodeWriter dryRun, TypeProvider provider)
        {
            using (dryRun.Scope())
            {
                DryRunProviderMembers(dryRun, provider);

                foreach (var nested in provider.NestedTypes)
                {
                    DryRunProviderBody(dryRun, nested);
                }
            }
        }

        internal static bool IsSimpleAsciiIdentifier(string identifier)
        {
            foreach (var c in identifier)
            {
                if (c >= 128 || c == '@' || c == '\\')
                {
                    return false;
                }
            }

            return true;
        }

        internal static string NormalizeIdentifier(string identifier)
        {
            if (IsSimpleAsciiIdentifier(identifier))
            {
                return identifier;
            }

            var token = SyntaxFactory.ParseToken(identifier);
            if (!token.IsMissing &&
                token.Text.Length == identifier.Length &&
                token.ValueText.Length > 0)
            {
                return token.ValueText;
            }

            return identifier.Length > 0 && identifier[0] == '@' ? identifier[1..] : identifier;
        }

        internal static string NormalizeNamespace(string? @namespace)
        {
            if (string.IsNullOrEmpty(@namespace))
            {
                return string.Empty;
            }

            if (IsSimpleAsciiIdentifier(@namespace))
            {
                return @namespace;
            }

            var segments = @namespace.Split('.');
            for (int i = 0; i < segments.Length; i++)
            {
                if (segments[i].Length > 0)
                {
                    segments[i] = NormalizeIdentifier(segments[i]);
                }
            }

            return string.Join(".", segments);
        }

        private static void AddBlockedName(string name, HashSet<string> blocked)
        {
            blocked.Add(NormalizeIdentifier(name));
        }

        private static void CollectTypeHierarchyMembers(
            CSharpType type,
            CompilationTypeNameIndex index,
            HashSet<string> blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<(string MetadataName, bool IncludePrivate)> visitedMetadataNames,
            bool includePrivateForSelf)
        {
            var isFirst = true;
            for (var current = type; current is not null; current = current.BaseType)
            {
                var includePrivate = isFirst && includePrivateForSelf;
                isFirst = false;

                var metadataName = CompilationTypeNameIndex.GetFullMetadataName(current);
                if (!visitedMetadataNames.Add((metadataName, includePrivate)))
                {
                    continue;
                }

                if (index.TryGetGeneratedProvider(metadataName, out var generatedProvider))
                {
                    CollectProviderWithHierarchy(generatedProvider, index, blocked, visitedProviders, visitedMetadataNames);
                }

                blocked.UnionWith(index.GetCompilationHierarchyMembers(metadataName, includePrivate));
            }
        }
    }
}
