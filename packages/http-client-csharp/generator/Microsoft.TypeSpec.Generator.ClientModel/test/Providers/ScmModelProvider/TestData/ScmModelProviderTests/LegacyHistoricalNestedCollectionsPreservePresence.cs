// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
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

    public static class HistoricalNestedCollectionRuntime
    {
        public static void Run(bool dictionary, bool nonNullable)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" && method.GetParameters().Length == 2);
            Payload Create(object values, object count) => (Payload)factory.Invoke(null, new object[] { values, count });
            foreach (var format in new[] { "W", "J" })
            {
                var options = new ModelReaderWriterOptions(format);
                var omitted = Create(null, nonNullable ? (object)0 : null);
                Assert.AreEqual(nonNullable, omitted.ArchiveSettings != null);
                var countOnly = Create(null, 0);
                Assert.IsNotNull(countOnly.ArchiveSettings);
                Assert.AreEqual(0, countOnly.ArchiveSettings.Count);
                object empty = dictionary ? new Dictionary<string, string>() : Array.Empty<string>();
                using (var json = JsonDocument.Parse(((IPersistableModel<Payload>)Create(empty, 0)).Write(options)))
                {
                    var values = json.RootElement.GetProperty("archiveSettings").GetProperty("values");
                    Assert.AreEqual(dictionary ? JsonValueKind.Object : JsonValueKind.Array, values.ValueKind);
                }
                object populated = dictionary ? new Dictionary<string, string> { ["key"] = "kept" } : new[] { "kept" };
                using (var json = JsonDocument.Parse(((IPersistableModel<Payload>)Create(populated, 0)).Write(options)))
                {
                    var values = json.RootElement.GetProperty("archiveSettings").GetProperty("values");
                    Assert.AreEqual("kept", dictionary ? values.GetProperty("key").GetString() : values[0].GetString());
                }
            }
        }
    }
}
