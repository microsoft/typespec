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

    public static class DynamicIntermediateRuntime
    {
        public static void Run(bool inherited)
        {
            var model = ((IPersistableModel<Payload>)new Payload()).Create(
                BinaryData.FromString("{\"middle\":{\"details\":{}}}"), new ModelReaderWriterOptions("J"));
            var details = model.Middle.Details;
#pragma warning disable SCME0001
            details.Patch.Set("$.custom"u8, 37);
#pragma warning restore SCME0001
            foreach (var format in new[] { "W", "J" })
            {
                // The ordinary dynamic inheritance serializers currently flush the same
                // patch in both base and derived WriteCore. The unflattened matrix
                // control records that existing output rather than changing it here.
                var expected = inherited ? "{\"middle\":{\"details\":{\"custom\":37,\"custom\":37}}}" : "{\"middle\":{\"details\":{\"custom\":37}}}";
                Assert.AreEqual(expected,
                    ((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions(format)).ToString());
            }
        }
    }
}
