// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ClientModel.Primitives;
using System.Linq;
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

    public static class RequiredCollectionRuntime
    {
        public static void Run(bool safe, bool dictionary, bool requiredLeaf)
        {
            var property = typeof(CollectionContent).GetProperty(safe ? "CollectionItems" : "Items");
            var wrapper = typeof(CollectionContent).GetProperty("CollectionProperties", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNull(property.SetMethod);
            object supplied = dictionary ? new Dictionary<string, string> { ["key"] = "value" } : new[] { "value" };
            var constructor = typeof(CollectionContent).GetConstructors().Single();
            var instance = (CollectionContent)constructor.Invoke(requiredLeaf ? new[] { supplied } : Array.Empty<object>());
            var options = new ModelReaderWriterOptions("W");
            var value = property.GetValue(instance);
            Assert.IsNotNull(value);
            Assert.AreSame(value, property.GetValue(instance));
            if (!requiredLeaf)
            {
                AssertJson("{\"collectionProperties\":{}}", ((IPersistableModel<CollectionContent>)instance).Write(options));
                Add(value, dictionary);
            }
            var populated = dictionary ? "{\"collectionProperties\":{\"items\":{\"key\":\"value\"}}}" : "{\"collectionProperties\":{\"items\":[\"value\"]}}";
            AssertJson(populated, ((IPersistableModel<CollectionContent>)instance).Write(options));
            var factory = typeof(SampleModelFactory).GetMethod("CollectionContent");
            Assert.AreEqual(safe ? "collectionItems" : "items", factory.GetParameters()[0].Name);
            var created = (CollectionContent)factory.Invoke(null, new[] { supplied });
            AssertJson(populated, ((IPersistableModel<CollectionContent>)created).Write(options));
            if (!requiredLeaf)
            {
                var defaults = (CollectionContent)factory.Invoke(null, new object[] { null });
                Assert.IsNotNull(property.GetValue(defaults));
                AssertJson("{\"collectionProperties\":{}}", ((IPersistableModel<CollectionContent>)defaults).Write(options));
            }
            var empty = dictionary ? "{\"collectionProperties\":{\"items\":{}}}" : "{\"collectionProperties\":{\"items\":[]}}";
            foreach (var payload in new[] { "{}", "{\"collectionProperties\":null}", "{\"collectionProperties\":{}}", empty, populated })
            {
                var read = ((IPersistableModel<CollectionContent>)instance).Create(BinaryData.FromString(payload), new ModelReaderWriterOptions("J"));
                var missing = payload == "{}" || payload == "{\"collectionProperties\":null}";
                Assert.AreEqual(!missing, wrapper.GetValue(read) != null);
                Assert.AreEqual(!missing, property.GetValue(read) != null);
                Assert.AreEqual(!missing, wrapper.GetValue(read) != null, "The getter must not resurrect deserialized missing required storage.");
                var expected = missing ? "{\"collectionProperties\":null}" : requiredLeaf && payload == "{\"collectionProperties\":{}}" ? empty : payload;
                AssertJson(expected, ((IPersistableModel<CollectionContent>)read).Write(options));
                if (!missing && payload != populated)
                {
                    Add(property.GetValue(read), dictionary);
                    AssertJson(populated, ((IPersistableModel<CollectionContent>)read).Write(options));
                }
            }
            var full = typeof(CollectionContent).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(CollectionProperties), typeof(IDictionary<string, BinaryData>) }, null);
            var absent = (CollectionContent)full.Invoke(new object[] { null, null });
            Assert.IsNull(wrapper.GetValue(absent));
            Assert.IsNull(property.GetValue(absent));
            AssertJson("{\"collectionProperties\":null}", ((IPersistableModel<CollectionContent>)absent).Write(options));
        }

        private static void Add(object collection, bool dictionary)
        {
            if (dictionary)
            {
                ((IDictionary<string, string>)collection).Add("key", "value");
            }
            else
            {
                ((IList<string>)collection).Add("value");
            }
        }

        private static void AssertJson(string expected, BinaryData actual)
        {
            using var expectedJson = JsonDocument.Parse(expected);
            using var actualJson = JsonDocument.Parse(actual);
            Assert.AreEqual(expectedJson.RootElement.GetRawText(), actualJson.RootElement.GetRawText());
        }
    }
}
