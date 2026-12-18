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

    public static class MappedOptionalDynamicCollectionRuntime
    {
        public static void Run()
        {
            var payload = new Payload();
            Assert.AreEqual("{}", Write(payload));
            payload.Details = new Details();
#pragma warning disable SCME0001
            payload.Details.Patch.Set("$.custom"u8, 37);
#pragma warning restore SCME0001
            Assert.AreEqual("{\"details\":{\"custom\":37}}", Write(payload));
        }

        private static string Write(Payload value)
            => ((IPersistableModel<Payload>)value).Write(new ModelReaderWriterOptions("W")).ToString();
    }
}
