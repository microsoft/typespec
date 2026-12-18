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

    public static class OptionalCollectionRuntime
    {
        public static void Run(bool dictionary, bool requiredOuter, bool chained)
        {
            var property = typeof(CollectionContent).GetProperties().Single(p => p.PropertyType.IsGenericType);
            var wrapper = typeof(CollectionContent).GetProperty("CollectionProperties", BindingFlags.Instance | BindingFlags.NonPublic);
            var instance = new CollectionContent();
            Assert.AreEqual(requiredOuter, wrapper.GetValue(instance) != null);
            var before = Write(instance);
            var collection = property.GetValue(instance);
            Assert.IsNotNull(collection);
            Assert.AreSame(collection, property.GetValue(instance));
            Assert.AreEqual(before, Write(instance), "Lazy access must not turn undefined ancestors into present empty objects.");
            Add(collection, dictionary);
            AssertItems(instance, dictionary, chained);
            var emptyItems = dictionary ? "{}" : "[]";
            var populatedItems = dictionary ? "{\"key\":\"value\"}" : "[\"value\"]";
            var emptyWrapper = chained ? "{\"details\":{}}" : "{}";
            foreach (var body in new[] { emptyWrapper, chained ? "{\"details\":{\"items\":" + emptyItems + "}}" : "{\"items\":" + emptyItems + "}",
                chained ? "{\"details\":{\"items\":" + populatedItems + "}}" : "{\"items\":" + populatedItems + "}" })
            {
                var payload = "{\"collectionProperties\":" + body + "}";
                var read = Read(instance, payload);
                Assert.AreEqual(payload, Write(read));
                var value = property.GetValue(read);
                Assert.AreEqual(payload, Write(read), "An undefined collection must remain undefined after access.");
                if (!payload.Contains("value"))
                {
                    Add(value, dictionary);
                }
                AssertItems(read, dictionary, chained);
            }
            foreach (var payload in new[] { "{}", "{\"collectionProperties\":null}" })
            {
                var read = Read(instance, payload);
                Assert.IsNull(wrapper.GetValue(read));
                var expected = requiredOuter ? "{\"collectionProperties\":null}" : "{}";
                Assert.AreEqual(expected, Write(read));
                var value = property.GetValue(read);
                if (requiredOuter)
                {
                    Assert.IsNull(value, "Required wire storage supplied as null must not be resurrected.");
                }
                else
                {
                    Assert.IsNotNull(value);
                    Assert.AreEqual(expected, Write(read));
                    Add(value, dictionary);
                    AssertItems(read, dictionary, chained);
                }
            }
        }

        private static CollectionContent Read(CollectionContent instance, string payload)
            => ((IPersistableModel<CollectionContent>)instance).Create(BinaryData.FromString(payload), new ModelReaderWriterOptions("J"));

        private static string Write(CollectionContent instance)
            => ((IPersistableModel<CollectionContent>)instance).Write(new ModelReaderWriterOptions("W")).ToString();

        private static void Add(object value, bool dictionary)
        {
            if (dictionary)
            {
                ((IDictionary<string, string>)value).Add("key", "value");
            }
            else
            {
                ((IList<string>)value).Add("value");
            }
        }

        private static void AssertItems(CollectionContent instance, bool dictionary, bool chained)
        {
            using var json = JsonDocument.Parse(Write(instance));
            var body = json.RootElement.GetProperty("collectionProperties");
            if (chained)
            {
                body = body.GetProperty("details");
            }
            var items = body.GetProperty("items");
            Assert.AreEqual("value", dictionary ? items.GetProperty("key").GetString() : items[0].GetString());
        }
    }
}
