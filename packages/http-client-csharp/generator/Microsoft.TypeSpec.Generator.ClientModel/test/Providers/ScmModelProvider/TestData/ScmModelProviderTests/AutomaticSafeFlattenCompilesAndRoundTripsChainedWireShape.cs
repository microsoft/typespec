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

    public static class SafeFlattenRuntime
    {
        public static void Run(bool enumLeaf)
        {
            var valueType = typeof(Payload).GetProperty("DetailsValue").PropertyType;
            var value = enumLeaf ? Enum.Parse(valueType, "Ready") : (object)42;
            var constructed = (Payload)Activator.CreateInstance(typeof(Payload), value);
            var factoryMethod = typeof(SampleModelFactory).GetMethod("Payload");
            var factory = (Payload)factoryMethod.Invoke(null, new[] { value });
            var defaults = SampleModelFactory.Payload();
            var property = typeof(Payload).GetProperty("DetailsValue");
            Assert.IsNull(typeof(Payload).GetProperty("Details"));
            Assert.AreEqual(value, property.GetValue(constructed));
            Assert.AreEqual(value, property.GetValue(factory));
            Assert.AreEqual(Activator.CreateInstance(valueType), property.GetValue(defaults));
            var options = new ModelReaderWriterOptions("W");
            foreach (var model in new[] { constructed, factory, defaults })
            {
                property.SetValue(model, value);
                Assert.AreEqual(value, property.GetValue(model));
                var json = ((IPersistableModel<Payload>)model).Write(options);
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;
                Assert.AreEqual(1, root.EnumerateObject().Count());
                var wireValue = root.GetProperty("details").GetProperty("settings").GetProperty("value");
                Assert.AreEqual(enumLeaf ? "\"ready\"" : "42", wireValue.GetRawText());
                var roundTrip = ((IPersistableModel<Payload>)defaults).Create(json, options);
                Assert.AreEqual(value, property.GetValue(roundTrip));
            }
            foreach (var json in new[] { "{}", "{\"details\":null}", "{\"details\":{}}", "{\"details\":{\"settings\":null}}" })
            {
                var missing = ((IPersistableModel<Payload>)defaults).Create(BinaryData.FromString(json), options);
                Assert.AreEqual(Activator.CreateInstance(valueType), property.GetValue(missing));
                property.SetValue(missing, value);
                var recovered = ((IPersistableModel<Payload>)defaults).Create(((IPersistableModel<Payload>)missing).Write(options), options);
                Assert.AreEqual(value, property.GetValue(recovered));
            }
            var responseValue = enumLeaf ? "\"busy\"" : "-7";
            var response = ((IPersistableModel<Payload>)defaults).Create(BinaryData.FromString("{\"details\":{\"settings\":{\"value\":" + responseValue + "}}}"), options);
            var expected = enumLeaf ? Enum.Parse(valueType, "Busy") : (object)(-7);
            Assert.AreEqual(expected, property.GetValue(response));
        }
    }
}
