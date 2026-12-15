// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;

namespace Microsoft.TypeSpec.Generator
{
    // A snapshot for one body-reference analysis pass, not a cache across provider rewrites.
    internal sealed class ExtensionMethodProviderIndex
    {
        private const int AmbiguousProviderIndex = -1;
        private readonly IReadOnlyList<TypeProvider> _providers;
        private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Name, string Receiver), int> _byReceiver = new();
        private readonly Dictionary<CSharpType, string> _typeNames = new(ReferenceEqualityComparer.Instance);

        public ExtensionMethodProviderIndex(IReadOnlyList<TypeProvider> providers)
        {
            _providers = providers;
            for (var providerIndex = 0; providerIndex < providers.Count; providerIndex++)
            {
                foreach (var method in providers[providerIndex].Methods)
                {
                    var signature = method.Signature;
                    if ((signature.Modifiers & MethodSignatureModifiers.Extension) == 0)
                    {
                        continue;
                    }

                    AddProvider(_byName, signature.Name, providerIndex);
                    if (signature.Parameters.Count > 0)
                    {
                        AddProvider(_byReceiver, (signature.Name, GetTypeName(signature.Parameters[0].Type)), providerIndex);
                    }
                }
            }
        }

        public TypeProvider? Find(string name, CSharpType? receiverType)
        {
            if (!_byName.TryGetValue(name, out var providerIndex))
            {
                return null;
            }

            if (receiverType == null)
            {
                return providerIndex != AmbiguousProviderIndex ? _providers[providerIndex] : null;
            }

            // ValueTuple's string equality is ordinal, just like the original scan.
            return _byReceiver.TryGetValue((name, GetTypeName(receiverType)), out providerIndex) &&
                providerIndex != AmbiguousProviderIndex
                ? _providers[providerIndex]
                : null;
        }

        private string GetTypeName(CSharpType type)
        {
            if (!_typeNames.TryGetValue(type, out var name))
            {
                name = ProviderReferenceMapAnalyzer.GetProviderTypeName(type);
                _typeNames.Add(type, name);
            }
            return name;
        }

        private static void AddProvider<TKey>(Dictionary<TKey, int> index, TKey key, int providerIndex) where TKey : notnull
        {
            // Multiple overloads within one provider are a single match. A match
            // in a different provider makes the key permanently ambiguous.
            if (!index.TryGetValue(key, out var existingProviderIndex))
            {
                index[key] = providerIndex;
            }
            else if (existingProviderIndex != providerIndex)
            {
                index[key] = AmbiguousProviderIndex;
            }
        }
    }
}
