// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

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

    public static class HistoricalIndependentObjectRuntime
    {
        public static void Run()
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" &&
                method.GetParameters().Length == 2 && method.GetParameters()[1].ParameterType == typeof(string));
            var direct = SampleModelFactory.Configuration("direct");
            var model = (Payload)factory.Invoke(null, new object[] { direct, "nested" });
            Assert.AreSame(direct, model.Configuration);
            Assert.AreEqual("nested", model.Settings.Configuration.Name);
            foreach (var format in new[] { "W", "J" })
            {
                using var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions(format)));
                Assert.AreEqual("direct", json.RootElement.GetProperty("configuration").GetProperty("name").GetString());
                Assert.AreEqual("nested", json.RootElement.GetProperty("settings").GetProperty("configuration").GetProperty("name").GetString());
            }
        }
    }
}
