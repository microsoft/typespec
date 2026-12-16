// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.ReferenceMap
{
    public class ExtensionMethodProviderIndexTests
    {
        [SetUp]
        public void SetUp() => MockHelpers.LoadMockGenerator();

        [Test]
        public void MatchesOrdinalNamesAndReceiverTypes()
        {
            var provider = CreateProvider("Extensions", ("Parse", typeof(int), true));
            var index = new ExtensionMethodProviderIndex([provider]);

            Assert.AreSame(provider, index.Find("Parse", typeof(int)));
            Assert.AreSame(provider, index.Find("Parse", null));
            Assert.IsNull(index.Find("parse", typeof(int)));
            Assert.IsNull(index.Find("Parse", typeof(string)));
            Assert.IsNull(index.Find("Missing", null));
        }

        [Test]
        public void MultipleOverloadsInOneProviderAreNotAmbiguous()
        {
            var first = CreateProvider("First", ("Parse", typeof(int), true), ("Parse", typeof(int), true), ("Parse", typeof(string), true));
            var second = CreateProvider("Second", ("Parse", typeof(string), true));
            var index = new ExtensionMethodProviderIndex([first, second]);

            Assert.AreSame(first, index.Find("Parse", typeof(int)));
            Assert.IsNull(index.Find("Parse", typeof(string)));
            Assert.IsNull(index.Find("Parse", null));
        }

        [Test]
        public void AmbiguityRemainsAfterAnotherOverload()
        {
            var first = CreateProvider("SameName", ("Parse", typeof(int), true), ("Parse", typeof(int), true));
            var second = CreateProvider("SameName", ("Parse", typeof(int), true), ("Parse", typeof(int), true));
            var index = new ExtensionMethodProviderIndex([first, second]);

            Assert.IsNull(index.Find("Parse", typeof(int)));
            Assert.IsNull(index.Find("Parse", null));
            // The old scan also treats repeated provider entries as ambiguous.
            Assert.IsNull(new ExtensionMethodProviderIndex([first, first]).Find("Parse", typeof(int)));
        }

        [Test]
        public void ParameterlessMethodsOnlyMatchUnknownReceiversAndNonExtensionsAreExcluded()
        {
            var provider = CreateProvider("Extensions", ("Parse", null, true), ("Normal", typeof(int), false));
            var index = new ExtensionMethodProviderIndex([provider]);

            Assert.AreSame(provider, index.Find("Parse", null));
            Assert.IsNull(index.Find("Parse", typeof(int)));
            Assert.IsNull(index.Find("Normal", null));
            Assert.IsNull(index.Find("Normal", typeof(int)));
            Assert.IsNull(new ExtensionMethodProviderIndex([]).Find("Parse", null));
        }

        [Test]
        public void RebuildingAfterMethodChangesDoesNotReuseAnIndex()
        {
            var provider = CreateProvider("Extensions", ("Parse", typeof(int), true));
            Assert.AreSame(provider, new ExtensionMethodProviderIndex([provider]).Find("Parse", typeof(int)));

            provider.Update(methods: []);

            Assert.IsNull(new ExtensionMethodProviderIndex([provider]).Find("Parse", typeof(int)));
        }

        [Test]
        public void RandomizedResultsMatchOriginalScan()
        {
            var random = new Random(71891);
            CSharpType?[] receivers = [null, typeof(int), typeof(string), typeof(bool)];
            for (var trial = 0; trial < 200; trial++)
            {
                var providers = Enumerable.Range(0, random.Next(8)).Select(i =>
                    CreateProvider($"Provider{i}", Enumerable.Range(0, random.Next(12)).Select(_ =>
                        ($"Method{random.Next(4)}", receivers[random.Next(receivers.Length)], random.Next(4) != 0)).ToArray())).ToArray();
                var index = new ExtensionMethodProviderIndex(providers);
                for (var query = 0; query < 20; query++)
                {
                    var name = $"Method{random.Next(5)}";
                    var receiver = receivers[random.Next(receivers.Length)];
                    Assert.AreSame(OriginalScan(providers, name, receiver), index.Find(name, receiver), $"trial {trial}, query {query}");
                }
            }
        }

        private static TypeProvider? OriginalScan(IReadOnlyList<TypeProvider> providers, string name, CSharpType? receiver)
        {
            TypeProvider? match = null;
            foreach (var provider in providers)
            {
                if (!provider.Methods.Any(method =>
                    method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension) &&
                    string.Equals(method.Signature.Name, name, StringComparison.Ordinal) &&
                    (receiver == null || method.Signature.Parameters.Count > 0 &&
                        string.Equals(ProviderReferenceMapAnalyzer.GetProviderTypeName(method.Signature.Parameters[0].Type),
                            ProviderReferenceMapAnalyzer.GetProviderTypeName(receiver), StringComparison.Ordinal))))
                {
                    continue;
                }
                if (match != null)
                {
                    return null;
                }
                match = provider;
            }
            return match;
        }

        private static TestTypeProvider CreateProvider(string name, params (string Name, CSharpType? Receiver, bool Extension)[] methods)
        {
            var provider = new TestTypeProvider(name, TypeSignatureModifiers.Internal | TypeSignatureModifiers.Static, ns: "Sample");
            provider.Update(methods: methods.Select(method => new MethodProvider(
                new MethodSignature(method.Name, $"",
                    MethodSignatureModifiers.Internal | MethodSignatureModifiers.Static |
                        (method.Extension ? MethodSignatureModifiers.Extension : 0),
                    typeof(void), $"", method.Receiver is { } receiver ? [new ParameterProvider("value", $"", receiver)] : []),
                MethodBodyStatement.Empty, provider)).ToArray());
            return provider;
        }
    }
}
