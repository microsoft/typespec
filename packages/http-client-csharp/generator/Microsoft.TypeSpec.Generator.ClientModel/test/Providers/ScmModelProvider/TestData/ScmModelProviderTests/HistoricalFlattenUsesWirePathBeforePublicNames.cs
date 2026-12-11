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

    public static class HistoricalMappedRuntime
    {
        public static void Run(bool chained)
        {
            var ctor = typeof(CapacityModel).GetConstructors().Single();
            Assert.AreEqual("shippedSize", ctor.GetParameters().Single().Name);
            var model = (CapacityModel)ctor.Invoke(new object[] { 31L });
            var leaf = typeof(CapacityModel).GetProperty("ShippedSize");
            Assert.AreEqual(31L, leaf.GetValue(model));
            leaf.SetValue(model, long.MaxValue);
            var options = new ModelReaderWriterOptions("W");
            using var json = JsonDocument.Parse(((IPersistableModel<CapacityModel>)model).Write(options));
            var nested = json.RootElement.GetProperty("capacity");
            if (chained)
            {
                nested = nested.GetProperty("value");
            }
            Assert.AreEqual(long.MaxValue, nested.GetProperty("size").GetInt64());
            var read = ((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString(chained
                ? "{\"capacity\":{\"value\":{\"size\":19}}}" : "{\"capacity\":{\"size\":19}}"), options);
            Assert.AreEqual(19L, leaf.GetValue(read));
        }
    }
}
