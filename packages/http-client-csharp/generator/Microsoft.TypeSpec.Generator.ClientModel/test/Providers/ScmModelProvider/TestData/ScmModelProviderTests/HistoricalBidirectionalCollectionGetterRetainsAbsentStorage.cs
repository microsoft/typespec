// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class HistoricalCollectionNullRuntime
    {
        public static void Run()
        {
            var model = new CollectionContent();
            Assert.IsNull(model.Items);
            Assert.AreEqual("{}", Write(model));
            var supplied = new List<string> { "caller" };
            model.Items = supplied;
            Assert.AreSame(supplied, model.Items);
            Assert.AreEqual("{\"collectionProperties\":{\"items\":[\"caller\"]}}", Write(model));
            model.Items = null;
            Assert.IsNull(model.Items);
            model.Items = supplied;
            Assert.AreSame(supplied, model.Items);
        }

        private static string Write(CollectionContent model)
            => ((IPersistableModel<CollectionContent>)model).Write(new ModelReaderWriterOptions("W")).ToString();
    }
}
