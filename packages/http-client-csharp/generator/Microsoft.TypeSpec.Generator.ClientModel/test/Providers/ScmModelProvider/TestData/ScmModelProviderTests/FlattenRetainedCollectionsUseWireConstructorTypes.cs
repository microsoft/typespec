// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Linq;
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

    public static class RetainedCollectionRuntime
    {
        public static void Run(string projectionName, bool chained, bool requiredHelper, bool legacy)
        {
            var constructor = typeof(Payload).GetConstructors().Single();
            var model = (Payload)constructor.Invoke(constructor.GetParameters().Select(parameter => parameter.ParameterType == typeof(string)
                ? (object)"initial" : new[] { "constructor-helper" }).ToArray());
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload");
            var enumerations = 0;
            IEnumerable<string> Values()
            {
                Assert.AreEqual(0, enumerations++, "A retained IEnumerable must be materialized once.");
                yield return "factory-helper";
            }
            var created = (Payload)factory.Invoke(null, factory.GetParameters().Select(parameter => parameter.Name == "helper"
                ? (object)Values() : "factory-value").ToArray());
            Assert.AreEqual(1, enumerations);
            foreach (var format in new[] { "W", "J" })
            {
                var options = new ModelReaderWriterOptions(format);
                var data = ((IPersistableModel<Payload>)created).Write(options);
                using var json = JsonDocument.Parse(data);
                var wire = json.RootElement.GetProperty("details");
                if (chained)
                {
                    wire = wire.GetProperty("inner");
                }
                Assert.AreEqual("factory-helper", wire.GetProperty("helper")[0].GetString());
                var read = ((IPersistableModel<Payload>)created).Create(data, options);
                Assert.AreEqual(data.ToString(), ((IPersistableModel<Payload>)read).Write(options).ToString());
            }
            var storage = typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model);
            var details = chained
                ? (Details)storage.GetType().GetProperty("Inner", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(storage)
                : (Details)storage;
            if (requiredHelper)
            {
                CollectionAssert.AreEqual(new[] { "constructor-helper" }, details.Helper);
            }
            typeof(Payload).GetProperty(projectionName).SetValue(model, "updated");
            Assert.AreSame(storage, typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model));
            if (requiredHelper)
            {
                CollectionAssert.AreEqual(new[] { "constructor-helper" }, details.Helper);
            }
            foreach (var empty in new[] { false, true })
            {
                var instance = (Payload)factory.Invoke(null, factory.GetParameters().Select(parameter => parameter.Name == "helper"
                    ? empty ? (object)Array.Empty<string>() : null : "leaf-only").ToArray());
                using var json = JsonDocument.Parse(((IPersistableModel<Payload>)instance).Write(new ModelReaderWriterOptions("J")));
                var wire = json.RootElement.GetProperty("details");
                if (chained)
                {
                    wire = wire.GetProperty("inner");
                }
                // Legacy factories historically materialize omitted collections. Only
                // ordinary providers use undefined tracking storage for absent inputs.
                Assert.AreEqual(requiredHelper || empty || legacy, wire.TryGetProperty("helper", out var helper));
                if (requiredHelper || empty || legacy)
                {
                    Assert.AreEqual(0, helper.GetArrayLength());
                }
            }
        }
    }
}
