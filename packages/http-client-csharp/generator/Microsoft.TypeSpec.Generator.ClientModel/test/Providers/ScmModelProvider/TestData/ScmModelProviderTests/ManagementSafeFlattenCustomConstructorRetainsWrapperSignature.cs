// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class CustomConstructorRuntime
    {
        public static void Run()
        {
            var payload = new Payload(new Sku("Standard"));
            Assert.AreEqual("Standard", payload.SkuName);
            var sku = new Sku("Supplied");
            var generated = new OverloadPayload(sku);
            Assert.AreSame(sku, generated.Sku);
            Assert.AreSame(sku, new OverloadPayload(sku, true).Sku);
            sku.Name = "Updated";
            Assert.AreEqual("Updated", generated.SkuName);
            Assert.AreEqual("{\"sku\":{\"name\":\"Updated\"}}", ((IPersistableModel<OverloadPayload>)generated).Write(new ModelReaderWriterOptions("W")).ToString());
        }
    }
}
