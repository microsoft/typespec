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

    public static class NestedFactoryRuntime
    {
        public static void Run()
        {
            const string id = "/subscriptions/sub/resourceGroups/rg/providers/Test/widgets/a";
            var options = new ModelReaderWriterOptions("W");
            var model = SampleModelFactory.VolumePatch(sizeGiB: 55L, managedByResourceId: id);
            Assert.AreEqual(55L, model.SizeGiB);
            Assert.AreEqual(id, model.ManagedByResourceId);
            Assert.AreEqual("{\"properties\":{\"sizeGiB\":55,\"managedBy\":{\"resourceId\":\"" + id + "\"}}}", ((IPersistableModel<VolumePatch>)model).Write(options).ToString());
            var roundTrip = ((IPersistableModel<VolumePatch>)model).Create(((IPersistableModel<VolumePatch>)model).Write(options), options);
            Assert.AreEqual(55L, roundTrip.SizeGiB);
            Assert.AreEqual(id, roundTrip.ManagedByResourceId);
            Assert.AreEqual("{}", ((IPersistableModel<VolumePatch>)SampleModelFactory.VolumePatch()).Write(options).ToString());
            Assert.AreEqual("{\"properties\":{\"sizeGiB\":55}}", ((IPersistableModel<VolumePatch>)SampleModelFactory.VolumePatch(sizeGiB: 55L)).Write(options).ToString());
            Assert.AreEqual(id, SampleModelFactory.VolumePatch(managedByResourceId: id).ManagedByResourceId);
        }
    }
}
