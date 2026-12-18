// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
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

    public static class HistoricalEnumRuntime
    {
        public static void Run(bool previouslyNullable)
        {
            var model = (CapacityModel)Activator.CreateInstance(typeof(CapacityModel), new object[] { new CapacityState("ready") });
            var property = typeof(CapacityModel).GetProperty("ShippedState");
            property.SetValue(model, new CapacityState("future-state"));
            var options = new ModelReaderWriterOptions("W");
            using var json = JsonDocument.Parse(((IPersistableModel<CapacityModel>)model).Write(options));
            Assert.AreEqual("future-state", json.RootElement.GetProperty("capacity").GetProperty("state").GetString());
            var read = ((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString("{\"capacity\":{\"state\":\"ready\"}}"), options);
            Assert.AreEqual(new CapacityState("ready"), property.GetValue(read));
            if (previouslyNullable)
            {
                Assert.IsNull(property.GetValue(((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString("{}"), options)));
            }
        }
    }
}
