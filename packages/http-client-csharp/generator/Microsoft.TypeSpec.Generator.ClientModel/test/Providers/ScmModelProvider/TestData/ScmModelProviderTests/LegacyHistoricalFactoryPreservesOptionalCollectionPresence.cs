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

    public static class HistoricalCollectionFactoryRuntime
    {
        public static void Run(bool dictionary)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" && method.GetParameters().Length == 3);
            Payload Create(string name, object values) => (Payload)factory.Invoke(null, new object[] { null, name, values });
            Assert.IsNull(Create(null, null).Properties);
            Assert.AreEqual("{}", ((IPersistableModel<Payload>)Create(null, null)).Write(new ModelReaderWriterOptions("W")).ToString());
            object empty = dictionary ? new Dictionary<string, string>() : Array.Empty<string>();
            object populated = dictionary ? new Dictionary<string, string> { ["key"] = "kept" } : new[] { "kept" };
            foreach (var values in new[] { empty, populated })
            {
                var model = Create(null, values);
                Assert.IsNotNull(model.Properties);
                using var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions("W")));
                var stored = json.RootElement.GetProperty("properties").GetProperty("values");
                Assert.AreEqual(dictionary ? JsonValueKind.Object : JsonValueKind.Array, stored.ValueKind);
                if (ReferenceEquals(values, populated))
                {
                    Assert.AreEqual("kept", dictionary ? stored.GetProperty("key").GetString() : stored[0].GetString());
                }
            }
            Assert.AreEqual("sibling", Create("sibling", null).Name);
            Assert.IsNull(((Payload)factory.Invoke(null, new object[] { "historically-unused", null, null })).Properties);
        }
    }
}
