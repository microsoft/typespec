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

    public static class HistoricalLeafAliasRuntime
    {
        public static void Run()
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" && method.GetParameters().Length == 3);
            Payload Create(string subnetId, string description = null, string legacy = null) =>
                (Payload)factory.Invoke(null, new object[] { subnetId, description, legacy });
            Assert.IsNull(Create(null).Properties);
            Assert.IsNull(Create(null, legacy: "unused").Properties);
            var model = Create("subnet-only");
            Assert.AreEqual("subnet-only", model.BackendSubnetId);
            Assert.IsNotNull(model.Properties.Backend.Subnet);
            using (var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions("W"))))
            {
                Assert.AreEqual("subnet-only", json.RootElement.GetProperty("properties").GetProperty("backend").GetProperty("subnet").GetProperty("id").GetString());
            }
            var sibling = Create(null, "sibling");
            Assert.AreEqual("sibling", sibling.Description);
            Assert.IsNull(sibling.Properties.Backend);
        }
    }
}
