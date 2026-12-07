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

    public static class OptionalConstructorRuntime
    {
        public static void Run(bool requiredLeaf)
        {
            var constructor = typeof(CapacityModel).GetConstructors().Single();
            var model = (CapacityModel)constructor.Invoke(requiredLeaf ? new object[] { "kept" } : Array.Empty<object>());
            var options = new ModelReaderWriterOptions("W");
            string Write() => ((IPersistableModel<CapacityModel>)model).Write(options).ToString();
            Assert.AreEqual(requiredLeaf ? "{\"capacity\":{\"name\":\"kept\"}}" : "{\"capacity\":{}}", Write());
            model.Description = "added";
            model.Description = null;
            Assert.AreEqual(requiredLeaf ? "{\"capacity\":{\"name\":\"kept\"}}" : "{\"capacity\":{}}", Write());
            using var json = JsonDocument.Parse(Write());
            Assert.IsFalse(json.RootElement.GetProperty("capacity").TryGetProperty("description", out _));
        }
    }
}
