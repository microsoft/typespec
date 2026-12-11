// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Linq;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class OptionalSiblingRuntime
    {
        public static void Run(bool chained)
        {
            var options = new ModelReaderWriterOptions("W");
            CapacityModel Read(string json) => ((IPersistableModel<CapacityModel>)new CapacityModel()).Create(BinaryData.FromString(json), options);
            string Write(CapacityModel model) => ((IPersistableModel<CapacityModel>)model).Write(options).ToString();
            string Wrap(string json) => chained ? "{\"capacity\":{\"details\":" + json + "}}" : "{\"capacity\":" + json + "}";
            foreach (var json in new[] { "{}", "{\"capacity\":{}}", Wrap("{}") }.Distinct())
            {
                var model = Read(json);
                Assert.IsNull(model.Size);
                Assert.IsNull(model.ClusterUri);
                model.Size = null;
                model.ClusterUri = null;
                Assert.AreEqual(json, Write(model));
            }
            var populated = Read(Wrap("{\"size\":31,\"uri\":\"https://example.com/cluster\"}"));
            populated.Size = null;
            Assert.AreEqual(new Uri("https://example.com/cluster"), populated.ClusterUri);
            Assert.AreEqual(Wrap("{\"uri\":\"https://example.com/cluster\"}"), Write(populated));
            populated.ClusterUri = null;
            Assert.AreEqual(Wrap("{}"), Write(populated));
            var fresh = new CapacityModel();
            fresh.Size = 31L;
            fresh.ClusterUri = new Uri("https://example.com/cluster");
            Assert.AreEqual(Wrap("{\"size\":31,\"uri\":\"https://example.com/cluster\"}"), Write(fresh));
            var factory = typeof(SampleModelFactory).GetMethods().Single(m => m.Name == nameof(CapacityModel));
            Assert.AreEqual("{}", Write((CapacityModel)factory.Invoke(null, new object[] { null, null })));
            Assert.AreEqual(31L, ((CapacityModel)factory.Invoke(null, new object[] { 31L, null })).Size);
        }
    }
}
