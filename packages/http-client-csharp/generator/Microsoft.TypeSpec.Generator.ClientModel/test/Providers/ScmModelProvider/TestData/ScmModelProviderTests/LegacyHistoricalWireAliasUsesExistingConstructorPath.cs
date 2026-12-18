// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System.ClientModel.Primitives;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class HistoricalWireAliasRuntime
    {
        public static void Run(bool chained)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" &&
                method.GetParameters().Length == 2 && method.GetParameters()[0].Name == "legacyValue");
            var model = (Payload)factory.Invoke(null, new object[] { "kept", null });
            Assert.AreEqual("kept", model.LegacyValue);
            Assert.AreEqual("kept", model.Value);
            using var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions("W")));
            var settings = json.RootElement.GetProperty("settings");
            Assert.AreEqual("kept", (chained ? settings.GetProperty("middle") : settings).GetProperty("value").GetString());
            var absent = (Payload)factory.Invoke(null, new object[] { null, null });
            Assert.IsNull(absent.Settings);
        }
    }
}
