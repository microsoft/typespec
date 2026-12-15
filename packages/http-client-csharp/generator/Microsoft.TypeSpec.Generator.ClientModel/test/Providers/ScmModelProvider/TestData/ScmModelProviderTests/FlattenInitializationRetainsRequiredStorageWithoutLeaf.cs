// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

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

    public static class RetainedStorageInitializationRuntime
    {
        public static void Run(string projectionName, bool chained)
        {
            var model = new Payload("required-helper");
            var outer = typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model);
            Assert.IsNotNull(outer, "Required retained constructor arguments must reconstruct the wrapper without a leaf argument.");
            var details = chained
                ? (Details)outer.GetType().GetProperty("Inner", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(outer)
                : (Details)outer;
            Assert.IsNotNull(details);
            Assert.AreEqual("required-helper", details.Helper);
            var projection = typeof(Payload).GetProperty(projectionName);
            Assert.IsNull(projection.GetValue(model));
            foreach (var format in new[] { "W", "J" })
            {
                var options = new ModelReaderWriterOptions(format);
                using var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(options));
                var wire = json.RootElement.GetProperty("details");
                if (chained)
                {
                    wire = wire.GetProperty("inner");
                }
                Assert.AreEqual("required-helper", wire.GetProperty("helper").GetString());
                var read = ((IPersistableModel<Payload>)model).Create(((IPersistableModel<Payload>)model).Write(options), options);
                var readOuter = typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(read);
                var readDetails = chained
                    ? (Details)readOuter.GetType().GetProperty("Inner", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(readOuter)
                    : (Details)readOuter;
                Assert.AreEqual("required-helper", readDetails.Helper);
            }
            projection.SetValue(model, "assigned");
            Assert.AreEqual("assigned", projection.GetValue(model));
            Assert.AreEqual("required-helper", details.Helper);
            Assert.AreSame(outer, typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model));
        }
    }
}
