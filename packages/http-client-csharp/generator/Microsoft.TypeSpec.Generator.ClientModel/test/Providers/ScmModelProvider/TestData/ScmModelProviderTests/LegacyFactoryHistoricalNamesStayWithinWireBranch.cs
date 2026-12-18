// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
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

    public static class HistoricalBranchRuntime
    {
        public static void Run(bool nested, string firstName, string configName)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload");
            foreach (var first in new[] { false, true })
            {
                foreach (var second in new[] { false, true })
                {
                    var model = (Payload)factory.Invoke(null, factory.GetParameters().Select(parameter => parameter.Name == firstName
                        ? first ? "first-value" : null : parameter.Name == configName && second ? "second-value" : null).ToArray());
                    foreach (var format in new[] { "W", "J" })
                    {
                        var options = new ModelReaderWriterOptions(format);
                        var data = ((IPersistableModel<Payload>)model).Write(options);
                        using var json = JsonDocument.Parse(data);
                        if (!first && !second)
                        {
                            Assert.IsNull(typeof(Payload).GetProperty("Properties", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(model));
                            continue;
                        }
                        var properties = json.RootElement.GetProperty("properties");
                        Check(properties, "first", "value", first, "first-value", nested);
                        Check(properties, "config", "text", second, "second-value", nested);
                        var read = ((IPersistableModel<Payload>)model).Create(data, options);
                        Assert.AreEqual(data.ToString(), ((IPersistableModel<Payload>)read).Write(options).ToString());
                    }
                }
            }
        }

        private static void Check(JsonElement properties, string branch, string leaf, bool present, string expected, bool nested)
        {
            if (!present)
            {
                Assert.IsTrue(!properties.TryGetProperty(branch, out var missing) || missing.ValueKind == JsonValueKind.Null);
                return;
            }
            var value = properties.GetProperty(branch);
            Assert.AreEqual(expected, nested ? value.GetProperty(leaf).GetString() : value.GetString());
        }
    }
}
