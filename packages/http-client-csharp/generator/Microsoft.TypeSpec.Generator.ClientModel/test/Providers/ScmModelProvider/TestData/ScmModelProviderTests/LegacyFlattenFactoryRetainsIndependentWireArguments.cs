// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

    public static class RetainedFactoryArgumentsRuntime
    {
        public static void Run(string projectionName, string retainedName, string parameterName, string shape)
        {
            var factory = typeof(SampleModelFactory).GetMethod("Payload");
            var parameters = factory.GetParameters();
            var helperIndex = Array.FindIndex(parameters, parameter => parameter.Name == parameterName);
            var leafIndex = 1 - helperIndex;
            var storage = typeof(Payload).GetProperty("Sku", BindingFlags.Instance | BindingFlags.NonPublic);
            var retained = typeof(Details).GetProperty(retainedName, BindingFlags.Instance | BindingFlags.NonPublic);
            var projection = typeof(Payload).GetProperty(projectionName);
            Payload Create(object helper, string leaf = null)
            {
                var args = new object[2];
                args[helperIndex] = helper;
                args[leafIndex] = leaf;
                return (Payload)factory.Invoke(null, args);
            }
            Assert.IsNull(storage.GetValue(SampleModelFactory.Payload()));
            Assert.IsNull(storage.GetValue(Create(null)));
            object value = shape == "value" ? 0 : shape == "dictionary" ? new Dictionary<string, string>() : "retained-id";
            var model = Create(value);
            var details = storage.GetValue(model);
            Assert.IsNotNull(details);
            Assert.AreEqual(value, retained.GetValue(details));
            Assert.IsNull(projection.GetValue(model));
            projection.SetValue(model, "projected-id");
            Assert.AreSame(details, storage.GetValue(model));
            Assert.AreEqual(value, retained.GetValue(details));
            Assert.AreEqual("projected-id", projection.GetValue(model));
            using (var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions("J"))))
            {
                Assert.AreEqual("projected-id", json.RootElement.GetProperty("sku").GetProperty(shape == "name-collision" ? "id" : "value").GetString());
            }
            if (shape == "dictionary")
            {
                var populated = Create(new Dictionary<string, string> { ["key"] = "kept" }, "leaf");
                Assert.AreEqual("kept", ((IDictionary<string, string>)retained.GetValue(storage.GetValue(populated)))["key"]);
            }
            else if (shape == "value")
            {
                Assert.AreEqual(42, retained.GetValue(storage.GetValue(Create(42, "leaf"))));
            }
            else
            {
                var both = Create("retained-id", "leaf-id");
                Assert.AreEqual("retained-id", retained.GetValue(storage.GetValue(both)));
                Assert.AreEqual("leaf-id", projection.GetValue(both));
            }
        }
    }
}
