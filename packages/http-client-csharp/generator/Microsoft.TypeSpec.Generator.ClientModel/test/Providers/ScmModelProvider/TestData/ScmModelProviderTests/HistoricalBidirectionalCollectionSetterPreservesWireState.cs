// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class HistoricalBidirectionalRuntime
    {
        public static void Run()
        {
            var model = new CollectionContent();
            Assert.IsNull(model.DetailsItems);
            var values = new List<string> { "first", "second" };
            model.DetailsItems = values;
            Assert.AreSame(values, model.DetailsItems);
            var options = new ModelReaderWriterOptions("J");
            var data = ((IPersistableModel<CollectionContent>)model).Write(options);
            using var json = JsonDocument.Parse(data);
            Assert.AreEqual("second", json.RootElement.GetProperty("collectionProperties").GetProperty("details").GetProperty("items")[1].GetString());
            var read = ((IPersistableModel<CollectionContent>)model).Create(data, options);
            CollectionAssert.AreEqual(values, read.DetailsItems);
            read.DetailsItems = new List<string> { "replacement" };
            Assert.AreEqual("replacement", read.DetailsItems[0]);
            read.DetailsItems = null;
            Assert.IsNull(read.DetailsItems);
        }
    }
}
