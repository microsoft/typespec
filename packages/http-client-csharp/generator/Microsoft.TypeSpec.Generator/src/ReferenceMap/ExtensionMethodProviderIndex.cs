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
        private readonly IReadOnlyList<TypeProvider> _providers;
        private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Name, string Receiver), int> _byReceiver = new();
        private readonly Dictionary<CSharpType, string> _typeNames = new(ReferenceEqualityComparer.Instance);

        public ExtensionMethodProviderIndex(IReadOnlyList<TypeProvider> providers)
        {
            _providers = providers;
            for (var i = 0; i < providers.Count; i++)
            {
                foreach (var method in providers[i].Methods)
                {
                    var signature = method.Signature;
                    if ((signature.Modifiers & MethodSignatureModifiers.Extension) == 0)
                    {
                        continue;
                    }

                    AddProvider(_byName, signature.Name, i);
                    if (signature.Parameters.Count > 0)
                    {
                        AddProvider(_byReceiver, (signature.Name, GetTypeName(signature.Parameters[0].Type)), i);
                    }
                }
            }
        }

        public TypeProvider? Find(string name, CSharpType? receiverType)
        {
            // ValueTuple's string equality is ordinal, just like the original scan.
            var found = receiverType == null
                ? _byName.TryGetValue(name, out var provider)
                : _byReceiver.TryGetValue((name, GetTypeName(receiverType)), out provider);
            return found && provider >= 0 ? _providers[provider] : null;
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

        private static void AddProvider<TKey>(Dictionary<TKey, int> index, TKey key, int provider) where TKey : notnull
        {
            // Multiple overloads within one provider are a single match. A match
            // in a different provider makes the key permanently ambiguous.
            if (!index.TryAdd(key, provider) && index[key] != provider)
            {
                index[key] = -1;
            }
        }
    }
}
