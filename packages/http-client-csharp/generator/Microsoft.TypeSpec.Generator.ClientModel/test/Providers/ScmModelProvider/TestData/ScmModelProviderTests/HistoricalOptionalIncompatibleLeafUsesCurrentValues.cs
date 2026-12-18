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

    public static class IncompatibleCurrentRuntime
    {
        public static void Run(bool safe, bool enumChange)
        {
            var instance = new CapacityModel();
            var property = typeof(CapacityModel).GetProperty(safe ? "CapacitySize" : "Size");
            Assert.IsNull(property.GetValue(instance));
            var enumType = Nullable.GetUnderlyingType(property.PropertyType);
            foreach (var value in enumChange ? new object[] { Activator.CreateInstance(enumType, new object[] { "ready" }), Activator.CreateInstance(enumType, new object[] { "future" }) }
                : new object[] { 0L, long.MinValue, long.MaxValue, 37L })
            {
                property.SetValue(instance, value);
                Assert.AreEqual(value, property.GetValue(instance));
                var data = ((IPersistableModel<CapacityModel>)instance).Write(new ModelReaderWriterOptions("W"));
                using var json = JsonDocument.Parse(data);
                var leaf = json.RootElement.GetProperty("capacity").GetProperty("size");
                if (enumChange)
                {
                    Assert.AreEqual(value.ToString(), leaf.GetString());
                }
                else
                {
                    Assert.AreEqual(value, leaf.GetInt64());
                }
                var read = ((IPersistableModel<CapacityModel>)instance).Create(data, new ModelReaderWriterOptions("J"));
                Assert.AreEqual(value, property.GetValue(read));
            }
        }
    }
}
