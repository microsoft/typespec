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

    public static class StaticWireRuntime
    {
        public static void Run(bool explicitFlatten, bool management)
        {
            var model = new Payload("first", "required-helper");
            var projected = typeof(Payload).GetProperty(explicitFlatten ? "Value" : "DetailsValue");
            var details = (Details)typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model);
            Assert.AreEqual("required-helper", details.Helper);
            projected.SetValue(model, "updated");
            Assert.AreSame(details, typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model));
            Assert.AreEqual("required-helper", details.Helper);
            var options = new ModelReaderWriterOptions("J");
            var data = ((IPersistableModel<Payload>)model).Write(options);
            using (var json = JsonDocument.Parse(data))
            {
                Assert.AreEqual("updated", json.RootElement.GetProperty("details").GetProperty("value").GetString());
                Assert.AreEqual("required-helper", json.RootElement.GetProperty("details").GetProperty("helper").GetString());
                Assert.IsFalse(json.RootElement.TryGetProperty("helper", out _));
            }
            var read = ((IPersistableModel<Payload>)model).Create(data, options);
            var readDetails = (Details)typeof(Payload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(read);
            Assert.AreEqual("required-helper", readDetails.Helper);
            projected.SetValue(read, "read-update");
            Assert.AreEqual("required-helper", readDetails.Helper);
            var factory = typeof(SampleModelFactory).GetMethod("Payload");
            CollectionAssert.AreEqual(new[] { explicitFlatten ? "value" : "detailsValue", "helper" },
                System.Linq.Enumerable.Select(factory.GetParameters(), p => p.Name));
            var created = (Payload)factory.Invoke(null, new object[] { "factory-value", "factory-helper" });
            using var factoryJson = JsonDocument.Parse(((IPersistableModel<Payload>)created).Write(options));
            Assert.AreEqual("factory-value", factoryJson.RootElement.GetProperty("details").GetProperty("value").GetString());
            Assert.AreEqual("factory-helper", factoryJson.RootElement.GetProperty("details").GetProperty("helper").GetString());
            var helperOnly = SampleModelFactory.Payload(helper: "retained");
            var helperDetails = helperOnly.Details;
            Assert.IsNotNull(helperDetails);
            Assert.AreEqual("retained", helperDetails.Helper);
            Assert.IsNull(projected.GetValue(helperOnly));
            projected.SetValue(helperOnly, "assigned");
            Assert.AreSame(helperDetails, helperOnly.Details);
            Assert.AreEqual("retained", helperDetails.Helper);
            var helperRoundTrip = ((IPersistableModel<Payload>)helperOnly).Create(((IPersistableModel<Payload>)helperOnly).Write(options), options);
            Assert.AreEqual("retained", helperRoundTrip.Details.Helper);
            var leafOnly = (Payload)factory.Invoke(null, new object[] { "leaf-only", null });
            Assert.AreEqual("leaf-only", projected.GetValue(leafOnly));
            Assert.IsNull(leafOnly.Details.Helper);
            foreach (var empty in new[] { SampleModelFactory.Payload(), (Payload)factory.Invoke(null, new object[] { null, null }) })
            {
                Assert.AreEqual(management, empty.Details is null);
            }
        }
    }
}
