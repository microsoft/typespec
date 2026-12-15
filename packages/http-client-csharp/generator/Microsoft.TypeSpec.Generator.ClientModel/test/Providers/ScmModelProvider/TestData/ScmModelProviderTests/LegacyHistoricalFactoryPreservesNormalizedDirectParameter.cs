// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class HistoricalDirectParameterRuntime
    {
        public static void Run()
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" && method.GetParameters().Length == 3);
            var model = (Payload)factory.Invoke(null, new object[] { "kept-etag", "kept-name", null });
            Assert.AreEqual("kept-etag", model.ETag);
            Assert.AreEqual("kept-name", model.Name);
            var etagOnly = (Payload)factory.Invoke(null, new object[] { "etag-only", null, null });
            Assert.AreEqual("etag-only", etagOnly.ETag);
            Assert.IsNull(etagOnly.Properties);
            Assert.IsNull(((Payload)factory.Invoke(null, new object[] { null, null, "unused" })).Properties);
        }
    }
}
