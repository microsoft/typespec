// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#pragma warning disable SCME0001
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

    public static class SafeDynamicRuntime
    {
        public static void Run()
        {
            var model = new DynamicPayload("original");
            Assert.IsNull(typeof(DynamicPayload).GetProperty("Details"));
            var details = model.Details;
            model.DetailsValue = "updated";
            Assert.AreSame(details, model.Details);
            var options = new ModelReaderWriterOptions("J");
            using (var beforePatch = JsonDocument.Parse(((IPersistableModel<DynamicPayload>)model).Write(options)))
            {
                Assert.AreEqual("updated", beforePatch.RootElement.GetProperty("details").GetProperty("value").GetString());
            }
            details.Patch.Set("$.value"u8, "patch");
            details.Patch.Set("$.custom"u8, 37);
            var data = ((IPersistableModel<DynamicPayload>)model).Write(options);
            using (var json = JsonDocument.Parse(data))
            {
                Assert.AreEqual("patch", json.RootElement.GetProperty("details").GetProperty("value").GetString());
                Assert.AreEqual(37, json.RootElement.GetProperty("details").GetProperty("custom").GetInt32());
                Assert.IsFalse(json.RootElement.TryGetProperty("detailsValue", out _));
            }
            var read = ((IPersistableModel<DynamicPayload>)model).Create(data, options);
            Assert.AreEqual("patch", read.DetailsValue);
            read.DetailsValue = "read-update";
            var created = SampleModelFactory.DynamicPayload("factory");
            using var factoryJson = JsonDocument.Parse(((IPersistableModel<DynamicPayload>)created).Write(options));
            Assert.AreEqual("factory", factoryJson.RootElement.GetProperty("details").GetProperty("value").GetString());
        }
    }
}
