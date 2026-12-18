// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ClientModel.Primitives;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class HistoricalCollectionRuntime
    {
        public static void Run(bool dictionary, bool chained, bool nullableLeaf)
        {
            var instance = new CollectionContent();
            var property = typeof(CollectionContent).GetProperty("ShippedItems");
            Assert.IsNotNull(property.SetMethod);
            Assert.AreEqual("{}", Write(instance));
            var undefined = property.GetValue(instance);
            Assert.IsNotNull(undefined);
            Assert.AreEqual("{}", Write(instance));
            object supplied = dictionary ? new Dictionary<string, string> { ["key"] = "value", ["other"] = "second" }
                : new List<string> { "value", "second" };
            property.SetValue(instance, supplied);
            Assert.AreSame(supplied, property.GetValue(instance), "Setter must retain the caller's mutable collection, not clone or drop it.");
            using (var json = JsonDocument.Parse(Write(instance)))
            {
                var body = json.RootElement.GetProperty("collectionProperties");
                if (chained)
                {
                    body = body.GetProperty("details");
                }
                var items = body.GetProperty("items");
                Assert.AreEqual("second", dictionary ? items.GetProperty("other").GetString() : items[1].GetString());
            }
            object empty = dictionary ? new Dictionary<string, string>() : new List<string>();
            property.SetValue(instance, empty);
            Assert.AreSame(empty, property.GetValue(instance));
            var bodyText = "{\"items\":" + (dictionary ? "{}" : "[]") + "}";
            if (chained)
            {
                bodyText = "{\"details\":" + bodyText + "}";
            }
            Assert.AreEqual("{\"collectionProperties\":" + bodyText + "}", Write(instance));
            if (nullableLeaf)
            {
                property.SetValue(instance, null);
                Assert.IsNull(property.GetValue(instance), "Explicit null is not an undefined or empty collection.");
                var nullBody = chained ? "{\"details\":{\"items\":null}}" : "{\"items\":null}";
                var payload = "{\"collectionProperties\":" + nullBody + "}";
                Assert.AreEqual(payload, Write(instance));
                var read = ((IPersistableModel<CollectionContent>)instance).Create(BinaryData.FromString(payload), new ModelReaderWriterOptions("J"));
                Assert.IsNull(property.GetValue(read));
                Assert.AreEqual(payload, Write(read));
            }
            property.SetValue(instance, supplied);
            Assert.AreSame(supplied, property.GetValue(instance));
            var factory = typeof(SampleModelFactory).GetMethod("CollectionContent");
            Assert.AreEqual("shippedItems", factory.GetParameters().Single().Name);
            var created = (CollectionContent)factory.Invoke(null, new[] { supplied });
            Assert.AreEqual(Write(instance), Write(created), "Factory must preserve every supplied item through the same canonical wire path.");
        }

        private static string Write(CollectionContent instance)
            => ((IPersistableModel<CollectionContent>)instance).Write(new ModelReaderWriterOptions("W")).ToString();
    }
}
