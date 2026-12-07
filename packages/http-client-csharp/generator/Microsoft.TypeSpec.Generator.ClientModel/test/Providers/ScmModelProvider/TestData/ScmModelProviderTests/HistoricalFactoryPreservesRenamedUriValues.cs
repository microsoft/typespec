// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class RenamedUriFactoryRuntime
    {
        public static void Run()
        {
            var uri = new Uri("https://example.com/cluster");
            var model = SampleModelFactory.ClusterPatch(uri: uri);
            Assert.AreEqual(uri, model.ClusterUri);
            var options = new ModelReaderWriterOptions("W");
            Assert.AreEqual("{\"properties\":{\"uri\":\"https://example.com/cluster\"}}", ((IPersistableModel<ClusterPatch>)model).Write(options).ToString());
            Assert.AreEqual("{}", ((IPersistableModel<ClusterPatch>)SampleModelFactory.ClusterPatch()).Write(options).ToString());
            Assert.AreEqual("{}", ((IPersistableModel<ClusterPatch>)SampleModelFactory.ClusterPatch(uri: null)).Write(options).ToString());
            var roundTrip = ((IPersistableModel<ClusterPatch>)model).Create(((IPersistableModel<ClusterPatch>)model).Write(options), options);
            Assert.AreEqual(uri, roundTrip.ClusterUri);
        }
    }
}
