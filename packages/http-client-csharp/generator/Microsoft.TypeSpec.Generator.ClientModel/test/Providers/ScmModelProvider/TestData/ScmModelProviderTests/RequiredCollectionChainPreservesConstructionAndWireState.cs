// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ClientModel.Primitives;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class RequiredCollectionChainRuntime
    {
        public static void Run(bool safe, bool dictionary)
        {
            var property = typeof(CollectionContent).GetProperty(safe ? "ContainerCollectionItems" : "Items");
            Assert.IsNull(property.SetMethod);
            var seed = new CollectionContent();
            var options = new ModelReaderWriterOptions("W");
            var emptyParent = "{\"container\":{\"collectionProperties\":{}}}";
            AssertJson(emptyParent, ((IPersistableModel<CollectionContent>)seed).Write(options));
            var factory = typeof(SampleModelFactory).GetMethod("CollectionContent");
            var defaults = (CollectionContent)factory.Invoke(null, new object[] { null });
            AssertJson(emptyParent, ((IPersistableModel<CollectionContent>)defaults).Write(options));
            object supplied = dictionary ? new Dictionary<string, string> { ["key"] = "value" } : new[] { "value" };
            var populated = dictionary ? "{\"container\":{\"collectionProperties\":{\"items\":{\"key\":\"value\"}}}}" : "{\"container\":{\"collectionProperties\":{\"items\":[\"value\"]}}}";
            var fromFactory = (CollectionContent)factory.Invoke(null, new[] { supplied });
            AssertJson(populated, ((IPersistableModel<CollectionContent>)fromFactory).Write(options));
            foreach (var instance in new[] { seed, defaults })
            {
                var value = property.GetValue(instance);
                Assert.IsNotNull(value);
                Assert.AreSame(value, property.GetValue(instance));
                if (dictionary)
                {
                    ((IDictionary<string, string>)value).Add("key", "value");
                }
                else
                {
                    ((IList<string>)value).Add("value");
                }
                AssertJson(populated, ((IPersistableModel<CollectionContent>)instance).Write(options));
            }
            foreach (var payload in new[] { "{}", "{\"container\":null}", "{\"container\":{}}", "{\"container\":{\"collectionProperties\":null}}", emptyParent, populated })
            {
                var read = ((IPersistableModel<CollectionContent>)seed).Create(BinaryData.FromString(payload), new ModelReaderWriterOptions("J"));
                var hasCollection = payload == emptyParent || payload == populated;
                Assert.AreEqual(hasCollection, property.GetValue(read) != null);
                var expected = payload == "{}" ? "{\"container\":null}" : payload == "{\"container\":{}}" ? "{\"container\":{\"collectionProperties\":null}}" : payload;
                AssertJson(expected, ((IPersistableModel<CollectionContent>)read).Write(options));
            }
            var full = typeof(CollectionContent).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(CollectionMiddle), typeof(IDictionary<string, BinaryData>) }, null);
            var missing = (CollectionContent)full.Invoke(new object[] { null, null });
            Assert.IsNull(property.GetValue(missing));
            AssertJson("{\"container\":null}", ((IPersistableModel<CollectionContent>)missing).Write(options));
        }

        private static void AssertJson(string expected, BinaryData actual)
        {
            using var expectedJson = JsonDocument.Parse(expected);
            using var actualJson = JsonDocument.Parse(actual);
            Assert.AreEqual(expectedJson.RootElement.GetRawText(), actualJson.RootElement.GetRawText());
        }
    }
}
