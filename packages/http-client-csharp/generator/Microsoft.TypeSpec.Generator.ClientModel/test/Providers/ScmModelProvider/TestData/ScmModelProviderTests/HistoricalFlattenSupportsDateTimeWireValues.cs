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

    public static class HistoricalDateTimeRuntime
    {
        public static void Run(bool safe, bool leafRequired)
        {
            var constructor = typeof(CapacityModel).GetConstructors().Single();
            var model = (CapacityModel)constructor.Invoke(new object[constructor.GetParameters().Length]);
            Assert.AreEqual(leafRequired && !safe ? (object)default(DateTimeOffset) : null, model.ShippedWhen);
            var timestamp = DateTimeOffset.Parse("2026-11-27T12:34:56Z");
            if (leafRequired)
            {
                var constructed = (CapacityModel)constructor.Invoke(new object[] { timestamp });
                Assert.AreEqual(timestamp, constructed.ShippedWhen);
            }
            model.ShippedWhen = timestamp;
            var options = new ModelReaderWriterOptions("W");
            using var json = JsonDocument.Parse(((IPersistableModel<CapacityModel>)model).Write(options));
            Assert.AreEqual(timestamp, json.RootElement.GetProperty("capacity").GetProperty("when").GetDateTimeOffset());
            var read = ((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString("{\"capacity\":{\"when\":\"2026-11-27T12:34:56Z\"}}"), options);
            Assert.AreEqual(timestamp, read.ShippedWhen);
            Assert.IsNull(((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString("{}"), options).ShippedWhen);
            model.ShippedWhen = null;
            Assert.AreEqual(leafRequired && !safe ? (object)timestamp : null, model.ShippedWhen);
        }
    }
}
