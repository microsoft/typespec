// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class HistoricalFlattenRuntime
    {
        public static void Run(bool safe, bool nullable, bool wrapperRequired, bool leafRequired)
        {
            var type = typeof(CapacityModel);
            var model = (CapacityModel)Activator.CreateInstance(type, nonPublic: true);
            var leaf = type.GetProperty(safe ? "CapacitySize" : "Size");
            Assert.AreEqual(nullable ? typeof(long?) : typeof(long), leaf.PropertyType);
            Assert.IsTrue(leaf.CanRead && leaf.CanWrite);
            Assert.AreEqual(nullable ? null : (object)0L, leaf.GetValue(model));
            var wrapper = type.GetProperty("Capacity", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNull(wrapper.GetValue(model));
            var options = new ModelReaderWriterOptions("W");
            if (!wrapperRequired)
            {
                using var absent = JsonDocument.Parse(((IPersistableModel<CapacityModel>)model).Write(options));
                Assert.IsFalse(absent.RootElement.TryGetProperty("capacity", out _));
            }
            foreach (var value in new[] { 0L, long.MinValue, long.MaxValue, 37L })
            {
                leaf.SetValue(model, value);
                Assert.AreEqual(value, leaf.GetValue(model));
                using var json = JsonDocument.Parse(((IPersistableModel<CapacityModel>)model).Write(options));
                Assert.AreEqual(value, json.RootElement.GetProperty("capacity").GetProperty("size").GetInt64());
            }
            var read = ((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString("{\"capacity\":{\"size\":19}}"), options);
            Assert.AreEqual(19L, leaf.GetValue(read));
            if (!leafRequired)
            {
                var omitted = ((IPersistableModel<CapacityModel>)model).Create(BinaryData.FromString("{\"capacity\":{}}"), options);
                Assert.AreEqual(nullable ? null : (object)0L, leaf.GetValue(omitted));
                using var json = JsonDocument.Parse(((IPersistableModel<CapacityModel>)omitted).Write(options));
                Assert.IsFalse(json.RootElement.GetProperty("capacity").TryGetProperty("size", out _));
            }
            if (nullable)
            {
                leaf.SetValue(model, null);
                Assert.AreEqual(!leafRequired || safe ? null : (object)37L, leaf.GetValue(model));
                if (!leafRequired)
                {
                    using var cleared = JsonDocument.Parse(((IPersistableModel<CapacityModel>)model).Write(options));
                    Assert.IsFalse(cleared.RootElement.GetProperty("capacity").TryGetProperty("size", out _));
                }
            }
        }
    }
}
