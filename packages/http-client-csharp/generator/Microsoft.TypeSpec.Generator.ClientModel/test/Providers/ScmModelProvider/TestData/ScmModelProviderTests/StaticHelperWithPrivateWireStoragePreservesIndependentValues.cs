// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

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

    public static class StaticIndependentRuntime
    {
        public static void Run()
        {
            var first = new Payload(new Details("one", "wire-one"));
            var second = new Payload(new Details("two", "wire-two"));
            var factory = SampleModelFactory.Payload(SampleModelFactory.Details("factory", "wire-factory"));
            var options = new ModelReaderWriterOptions("J");
            foreach (var item in new[] { (first, "one", "wire-one"), (second, "two", "wire-two"), (factory, "factory", "wire-factory") })
            {
                var data = ((IPersistableModel<Payload>)item.Item1).Write(options);
                using var json = JsonDocument.Parse(data);
                Assert.AreEqual(item.Item2, json.RootElement.GetProperty("details").GetProperty("value").GetString());
                Assert.AreEqual(item.Item3, json.RootElement.GetProperty("details").GetProperty("helper").GetString());
                var read = ((IPersistableModel<Payload>)item.Item1).Create(data, options);
                Assert.AreEqual(item.Item3, read.Details.WireHelper);
                read.Details.Value = "changed";
                using var changed = JsonDocument.Parse(((IPersistableModel<Payload>)read).Write(options));
                Assert.AreEqual(item.Item3, changed.RootElement.GetProperty("details").GetProperty("helper").GetString());
                Assert.AreEqual("changed", changed.RootElement.GetProperty("details").GetProperty("value").GetString());
            }
            Assert.AreEqual("infrastructure", Details.Helper);
            Assert.AreEqual("wire-one", first.Details.WireHelper);
            Assert.AreEqual("wire-two", second.Details.WireHelper);
        }
    }
}
