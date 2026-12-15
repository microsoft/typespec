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

    public static class ReorderedFactoryRuntime
    {
        public static void Run()
        {
            var current = SampleModelFactory.Payload("current-name", new[] { "current-host" }, "current-etag");
            var historical = SampleModelFactory.Payload("historical-etag", "historical-name", new[] { "historical-host" });
            foreach (var (value, prefix) in new[] { (current, "current"), (historical, "historical") })
            {
                Assert.AreEqual(prefix + "-name", value.Name);
                Assert.AreEqual(new[] { prefix + "-host" }, value.Hostnames);
                Assert.AreEqual(prefix + "-etag", value.ETag);
            }

            Assert.IsNull(SampleModelFactory.Payload().Properties);
            Assert.IsNull(SampleModelFactory.Payload((string)null, (string)null, null).Properties);
            var named = SampleModelFactory.Payload(eTag: "named-etag");
            Assert.AreEqual("named-etag", named.ETag);
            Assert.IsNull(named.Properties);
            Assert.AreEqual("{}", ((IPersistableModel<Payload>)SampleModelFactory.Payload()).Write(new ModelReaderWriterOptions("W")).ToString());
        }
    }
}
