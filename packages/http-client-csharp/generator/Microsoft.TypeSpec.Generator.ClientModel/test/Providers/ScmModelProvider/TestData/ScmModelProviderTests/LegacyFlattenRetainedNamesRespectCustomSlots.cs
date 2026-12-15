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

    public static class CustomRetainedNameRuntime
    {
        public static void Run(string shape)
        {
            var model = (Payload)Create(typeof(Payload), "root");
            if (shape.StartsWith("exact", StringComparison.Ordinal))
            {
                typeof(Payload).GetProperty("foo").SetValue(model, "outer-exact");
            }
            var options = new ModelReaderWriterOptions("J");
            var data = ((IPersistableModel<Payload>)model).Write(options);
            using var json = JsonDocument.Parse(data);
            var exact = shape.StartsWith("exact", StringComparison.Ordinal);
            var retained = json.RootElement.GetProperty("details").GetProperty(exact ? "foo" : shape == "mapped" ? "helper" : "sku").GetString();
            var outer = exact ? json.RootElement.GetProperty("foo").GetString()
                : shape == "mapped" ? json.RootElement.GetProperty("outerHelper").GetString()
                : json.RootElement.GetProperty("sku").GetProperty("name").GetString();
            Assert.AreNotEqual(retained, outer);
            Assert.IsNotNull(retained);
            Assert.IsNotNull(outer);
            var read = ((IPersistableModel<Payload>)model).Create(data, options);
            using var roundTrip = JsonDocument.Parse(((IPersistableModel<Payload>)read).Write(options));
            Assert.AreEqual(retained, roundTrip.RootElement.GetProperty("details").GetProperty(exact ? "foo" : shape == "mapped" ? "helper" : "sku").GetString());
            if (!exact)
            {
                Assert.AreEqual(data.ToString(), ((IPersistableModel<Payload>)read).Write(options).ToString());
            }
        }

        private static object Create(Type type, string prefix)
        {
            if (type == typeof(Payload))
            {
                var constructor = type.GetConstructors().OrderByDescending(candidate => candidate.GetParameters().Length).First();
                return constructor.Invoke(constructor.GetParameters().Select(parameter => parameter.ParameterType == typeof(string)
                    ? (object)(prefix + "-" + parameter.Name) : Create(parameter.ParameterType, prefix + "-" + parameter.Name)).ToArray());
            }
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == type.Name);
            return factory.Invoke(null, factory.GetParameters().Select(parameter => parameter.ParameterType == typeof(string)
                ? (object)(prefix + "-" + parameter.Name) : Create(parameter.ParameterType, prefix + "-" + parameter.Name)).ToArray());
        }
    }
}
