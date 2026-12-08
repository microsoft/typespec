// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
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
        internal static TypeScopeBlockedNames Collect(TypeProvider provider, CompilationTypeNameIndex index)
        {
            var blocked = TypeScopeBlockedNames.CloneFrom(index.ObjectMemberNames);
            var visitedProviders = new HashSet<TypeProvider>(ReferenceEqualityComparer.Instance);
            var visitedMetadataNames = new HashSet<string>(StringComparer.Ordinal);

            var owner = provider.SerializationProviderOwner ?? provider;
            CollectProviderWithHierarchy(owner, index, blocked, visitedProviders, visitedMetadataNames);

            for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                CollectProviderWithHierarchy(declaring, index, blocked, visitedProviders, visitedMetadataNames);
            }

            var dryRunDeclarations = new HashSet<string>(StringComparer.Ordinal);
            CollectDeclarationsByDryRun(provider, dryRunDeclarations);
            foreach (var name in dryRunDeclarations)
            {
                blocked.AddNonColorColorValue(name);
            }

            return blocked;
        }

        private static void CollectProviderWithHierarchy(
            TypeProvider? provider,
            CompilationTypeNameIndex index,
            TypeScopeBlockedNames blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<string> visitedMetadataNames)
        {
            if (provider is null || !visitedProviders.Add(provider))
            {
                return;
            }

            CollectDeclaredMembers(provider, blocked);

            foreach (var serialization in provider.SerializationProviders)
            {
                CollectProviderWithHierarchy(serialization, index, blocked, visitedProviders, visitedMetadataNames);
            }

            foreach (var nested in provider.NestedTypes)
            {
                AddBlockedName(nested.Type.Name, blocked.TypeNames);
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

        private static void CollectDeclaredMembers(TypeProvider provider, TypeScopeBlockedNames blocked)
        {
            if (provider.DeclaringTypeProvider is not null || provider.Type.Arguments.Count > 0)
            {
                AddBlockedName(provider.Type.Name, blocked.TypeNames);
            }

            foreach (var typeArg in provider.Type.Arguments)
            {
                AddBlockedName(typeArg.Name, blocked.TypeNames);
            }

            if (provider.Fields.Count == 1)
            {
                blocked.AddNonColorColorValue(StripVerbatimPrefix(provider.Fields[0].Name));
            }
            else if (provider.Fields.Count > 1)
            {
                var fieldNames = new HashSet<string>(StringComparer.Ordinal);
                using (var fieldWriter = new CodeWriter(fieldNames))
                {
                    foreach (var field in provider.Fields)
                    {
                        fieldWriter.WriteDeclaration(field.Declaration);
                    }
                }
                foreach (var name in fieldNames)
                {
                    blocked.AddNonColorColorValue(name);
                }
            }

            foreach (var property in provider.Properties)
            {
                var propName = StripVerbatimPrefix(property.Name);
                var propType = property.Type;
                if (propType.DeclaringType is null &&
                    !propType.IsArray &&
                    (!propType.IsValueType || !propType.IsNullable) &&
                    string.Equals(propType.Name, propName, StringComparison.Ordinal))
                {
                    blocked.AddColorColorProperty(propName, CompilationTypeNameIndex.GetFullMetadataName(propType));
                }
                else
                {
                    blocked.AddNonColorColorValue(propName);
                }
            }

            foreach (var ctor in provider.Constructors)
            {
                foreach (var param in ctor.Signature.Parameters)
                {
                    blocked.AddNonColorColorValue(StripVerbatimPrefix(param.Name));
                }
            }

            foreach (var method in provider.Methods)
            {
                if (!method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Operator))
                {
                    blocked.AddNonColorColorValue(StripVerbatimPrefix(method.Signature.Name));
                }
                foreach (var param in method.Signature.Parameters)
                {
                    blocked.AddNonColorColorValue(StripVerbatimPrefix(param.Name));
                }
                if (method.Signature.GenericArguments is { } genericArgs)
                {
                    foreach (var genericArg in genericArgs)
                    {
                        AddBlockedName(genericArg.Name, blocked.TypeNames);
                    }
                }
            }
        }

        private static void CollectDeclarationsByDryRun(TypeProvider provider, HashSet<string> blocked)
        {
            using var dryRun = new CodeWriter(blocked);
            if (provider.DeclaringTypeProvider is not null)
            {
                var declaringChain = new List<TypeProvider>();
                for (var declaring = provider.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
                {
                    declaringChain.Add(declaring);
                }

                DryRunWithEnclosingScopes(dryRun, declaringChain, declaringChain.Count - 1, provider);
            }
            else
            {
                DryRunProviderBody(dryRun, provider);
            }
        }

        private static void DryRunWithEnclosingScopes(
            CodeWriter dryRun,
            List<TypeProvider> declaringChain,
            int index,
            TypeProvider target)
        {
            if (index < 0)
            {
                DryRunProviderBody(dryRun, target);
                return;
            }

            using (dryRun.Scope())
            {
                foreach (var field in declaringChain[index].Fields)
                {
                    dryRun.WriteField(field);
                }

                DryRunWithEnclosingScopes(dryRun, declaringChain, index - 1, target);
            }
        }

        private static void DryRunProviderBody(CodeWriter dryRun, TypeProvider provider)
        {
            using (dryRun.Scope())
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

                foreach (var nested in provider.NestedTypes)
                {
                    DryRunProviderBody(dryRun, nested);
                }
            }
        }

        private static void AddBlockedName(string name, HashSet<string> blocked)
        {
            blocked.Add(StripVerbatimPrefix(name));
        }

        private static string StripVerbatimPrefix(string name) =>
            name.Length > 0 && name[0] == '@' ? name[1..] : name;

        private static void CollectTypeHierarchyMembers(
            CSharpType type,
            CompilationTypeNameIndex index,
            TypeScopeBlockedNames blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<string> visitedMetadataNames,
            bool includePrivateForSelf)
        {
            var isFirst = true;
            for (var current = type; current is not null; current = current.BaseType)
            {
                var includePrivate = isFirst && includePrivateForSelf;
                isFirst = false;

                var metadataName = CompilationTypeNameIndex.GetFullMetadataName(current);
                if (!visitedMetadataNames.Add(metadataName))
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
