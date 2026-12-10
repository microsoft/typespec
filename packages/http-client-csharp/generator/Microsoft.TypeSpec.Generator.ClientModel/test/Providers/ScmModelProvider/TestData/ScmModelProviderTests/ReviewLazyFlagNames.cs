// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewLazyFlagRuntime
    {
        public static void Run(string alias, string siblingName)
        {
            var instance = new Payload();
            var sibling = typeof(Payload).GetProperty(siblingName);
            var wireName = siblingName == "Other" ? "other" : "detailsIsLazy";
            Assert.AreEqual("{}", Write(instance));
            var items = (IList<string>)typeof(Payload).GetProperty(alias).GetValue(instance);
            Assert.IsNotNull(items);
            Assert.AreEqual("{}", Write(instance));
            sibling.SetValue(instance, "independent");
            using (var json = JsonDocument.Parse(Write(instance)))
            {
                Assert.AreEqual("independent", json.RootElement.GetProperty(wireName).GetString());
                Assert.IsFalse(json.RootElement.TryGetProperty("details", out _));
            }
            items.Add("item");
            using (var json = JsonDocument.Parse(Write(instance)))
            {
                Assert.AreEqual("item", json.RootElement.GetProperty("details").GetProperty("items")[0].GetString());
                Assert.AreEqual("independent", json.RootElement.GetProperty(wireName).GetString());
            }
            sibling.SetValue(instance, null);
            using (var json = JsonDocument.Parse(Write(instance)))
            {
                Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty(wireName).ValueKind);
            }
        }
        private static string Write(Payload instance) => ((IPersistableModel<Payload>)instance).Write(new ModelReaderWriterOptions("W")).ToString();
    }
}
