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

    public static class OptionalScalarRuntime
    {
        public static void Run(bool chained)
        {
            var model = new CapacityModel();
            var projection = typeof(CapacityModel).GetProperties().Single(p => p.PropertyType == typeof(DateTimeOffset?));
            var options = new ModelReaderWriterOptions("W");
            string Write(CapacityModel value) => ((IPersistableModel<CapacityModel>)value).Write(options).ToString();
            CapacityModel Read(string json) => ((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString(json), options);
            Assert.AreEqual("{}", Write(model));
            Assert.IsNull(projection.GetValue(model));
            projection.SetValue(model, null);
            Assert.AreEqual("{}", Write(model), "Clearing a missing leaf must not construct its ancestors.");
            foreach (var json in chained ? new[] { "{}", "{\"capacity\":{}}", "{\"capacity\":{\"details\":{}}}" } : new[] { "{}", "{\"capacity\":{}}" })
            {
                var read = Read(json);
                Assert.IsNull(projection.GetValue(read));
                Assert.AreEqual(json, Write(read), "A getter must preserve the exact absent/empty ancestor state.");
                projection.SetValue(read, null);
                Assert.AreEqual(json, Write(read), "Null clears only an existing optional nonnullable leaf.");
            }
            var timestamp = DateTimeOffset.Parse("2026-11-27T12:34:56Z");
            projection.SetValue(model, timestamp);
            using (var json = JsonDocument.Parse(Write(model)))
            {
                var leaf = json.RootElement.GetProperty("capacity");
                if (chained)
                {
                    leaf = leaf.GetProperty("details");
                }
                Assert.AreEqual(timestamp, leaf.GetProperty("startTime").GetDateTimeOffset());
            }
            Assert.AreEqual(timestamp, projection.GetValue(Read(Write(model))));
            projection.SetValue(model, null);
            Assert.AreEqual(chained ? "{\"capacity\":{\"details\":{}}}" : "{\"capacity\":{}}", Write(model));
        }
    }
}
