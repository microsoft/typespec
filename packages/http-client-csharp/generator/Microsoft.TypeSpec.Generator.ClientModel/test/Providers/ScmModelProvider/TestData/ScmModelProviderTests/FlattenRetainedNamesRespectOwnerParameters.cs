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

    public static class RetainedNameRuntime
    {
        public static void Run(string shape)
        {
            var model = (Payload)Create(typeof(Payload), "root");
            foreach (var format in new[] { "W", "J" })
            {
                var options = new ModelReaderWriterOptions(format);
                var data = ((IPersistableModel<Payload>)model).Write(options);
                using var json = JsonDocument.Parse(data);
                var details = json.RootElement.GetProperty("details");
                if (shape == "chained")
                {
                    details = details.GetProperty("inner");
                }
                var nested = details.GetProperty("helper").GetString();
                var other = shape == "wrapper" || shape == "shared" || shape == "distinct"
                    ? json.RootElement.GetProperty("other").GetProperty(shape == "distinct" ? "otherHelper" : "helper").GetString()
                    : json.RootElement.GetProperty("helper").GetString();
                Assert.IsNotNull(nested);
                Assert.IsNotNull(other);
                Assert.AreNotEqual(nested, other, "Independent storage paths must retain independent helper values.");
                var read = ((IPersistableModel<Payload>)model).Create(data, options);
                Assert.AreEqual(data.ToString(), ((IPersistableModel<Payload>)read).Write(options).ToString());
            }
        }

        private static object Create(Type type, string prefix)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == type.Name);
            return factory.Invoke(null, factory.GetParameters().Select(parameter => parameter.ParameterType == typeof(string)
                ? (object)(prefix + "-" + parameter.Name) : Create(parameter.ParameterType, prefix + "-" + parameter.Name)).ToArray());
        }
    }
}
