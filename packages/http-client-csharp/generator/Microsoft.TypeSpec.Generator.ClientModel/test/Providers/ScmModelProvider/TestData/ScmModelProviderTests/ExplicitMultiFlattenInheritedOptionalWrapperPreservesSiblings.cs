// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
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

    public static class MultiFlattenRuntime
    {
        public static void Run()
        {
            var model = new MultiPayload("resource");
            var options = new ModelReaderWriterOptions("W");
            string Write(MultiPayload value) => ((IPersistableModel<MultiPayload>)value).Write(options).ToString();
            Assert.IsNull(model.Channel);
            Assert.IsNull(model.Count);
            model.Channel = null;
            model.Count = null;
            Assert.IsNull(model.Properties, "Null must not invent an absent wrapper.");
            model.Channel = "stable";
            model.Count = 7;
            model.Disabled = true;
            model.Count = null;
            model.Channel = null;
            Assert.AreEqual("stable", model.Channel, "Null cannot erase a required wire leaf or its siblings.");
            Assert.AreEqual(7, model.Count);
            Assert.AreEqual(true, model.Disabled);
            model.Disabled = null;
            Assert.AreEqual("stable", model.Channel);
            var read = ((IPersistableModel<MultiPayload>)model).Create(BinaryData.FromString(Write(model)), options);
            Assert.AreEqual("stable", read.Channel);
            Assert.AreEqual(7, read.Count);
            using var json = JsonDocument.Parse(Write(read));
            Assert.AreEqual("stable", json.RootElement.GetProperty("properties").GetProperty("channel").GetString());
        }
    }
}
