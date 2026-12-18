// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class RecursiveEagerRuntime
    {
        public static void Run()
        {
            var model = (IPersistableModel<FooData>)new FooData();
            var options = new ModelReaderWriterOptions("J");
            var copy = model.Create(BinaryData.FromString("{\"properties\":{\"name\":\"outer\",\"nestedProperty\":{\"properties\":{\"name\":\"inner\"}}}}"), options);
            if (copy.Name != "outer" || copy.NestedPropertyProperties.Name != "inner")
            {
                throw new InvalidOperationException("Recursive model-valued projection lost wire values.");
            }
            copy.NestedPropertyProperties.Name = "changed";
            var roundTrip = model.Create(((IPersistableModel<FooData>)copy).Write(options), options);
            if (roundTrip.Name != "outer" || roundTrip.NestedPropertyProperties.Name != "changed")
            {
                throw new InvalidOperationException("Recursive projection did not preserve its original wire path.");
            }
        }
    }
}
