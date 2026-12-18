// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ClientModel.Primitives;
using System.Collections.Generic;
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

    public static class MappedOptionalCollectionRuntime
    {
        public static void Run(string alias, string lazyField)
        {
            var payload = new Payload();
            var items = (IList<string>)typeof(Payload).GetProperty(alias).GetValue(payload);
            var lazy = typeof(Payload).GetField(lazyField, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsTrue((bool)lazy.GetValue(payload));
            Assert.AreEqual("{}", Write(payload));
            payload.Details = new Details();
            Assert.AreEqual("{\"details\":{}}", Write(payload));
            items = (IList<string>)typeof(Payload).GetProperty(alias).GetValue(payload);
            items.Add("item");
            using var json = JsonDocument.Parse(Write(payload));
            Assert.AreEqual("item", json.RootElement.GetProperty("details").GetProperty("items")[0].GetString());
        }

        private static string Write(Payload payload) =>
            ((IPersistableModel<Payload>)payload).Write(new ModelReaderWriterOptions("W")).ToString();
    }
}