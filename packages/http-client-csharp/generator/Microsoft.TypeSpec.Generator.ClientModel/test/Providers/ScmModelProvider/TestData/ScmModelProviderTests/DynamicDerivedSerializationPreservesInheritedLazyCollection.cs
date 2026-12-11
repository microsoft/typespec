// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ClientModel.Primitives;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class InheritedLazyCollectionRuntime
    {
        public static void Run(string projectionName, bool dictionary)
        {
            var projection = typeof(LazyBase).GetProperty(projectionName);
            foreach (var format in new[] { "W", "J" })
            {
                var options = new ModelReaderWriterOptions(format);
                var model = new LazyDerived { Name = "derived" };
                string Write() => ((IPersistableModel<LazyDerived>)model).Write(options).ToString();
                var before = Write();
                Assert.AreEqual("{\"name\":\"derived\"}", before);
                var collection = projection.GetValue(model);
                Assert.IsNotNull(collection);
                Assert.AreSame(collection, projection.GetValue(model));
                Assert.AreEqual(before, Write(), "Accessing an inherited lazy collection must not serialize its absent wrapper.");
                Assert.AreEqual(before, ((IPersistableModel<LazyBase>)model).Write(options).ToString(),
                    "The base and dynamic derived serializers must agree about inherited wire presence.");
                if (dictionary)
                {
                    ((IDictionary<string, string>)collection).Add("key", "value");
                }
                else
                {
                    ((IList<string>)collection).Add("value");
                }
                using (var json = JsonDocument.Parse(Write()))
                {
                    var items = json.RootElement.GetProperty("collectionProperties").GetProperty("items");
                    Assert.AreEqual("value", dictionary ? items.GetProperty("key").GetString() : items[0].GetString());
                    Assert.AreEqual("derived", json.RootElement.GetProperty("name").GetString());
                }

                model = new LazyDerived { CollectionProperties = new LazyDetails(), Name = "explicit" };
                using var explicitJson = JsonDocument.Parse(Write());
                Assert.IsTrue(explicitJson.RootElement.TryGetProperty("collectionProperties", out var wrapper),
                    "Explicitly supplied empty wire storage must not be mistaken for lazy storage.");
                Assert.AreEqual("{}", wrapper.GetRawText());
            }
        }
    }
}
