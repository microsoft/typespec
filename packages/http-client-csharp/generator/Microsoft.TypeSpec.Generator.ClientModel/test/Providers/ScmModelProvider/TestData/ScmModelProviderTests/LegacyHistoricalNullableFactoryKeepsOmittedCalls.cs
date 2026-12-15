// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using NUnit.Framework;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class HistoricalNullableFactoryRuntime
    {
        public static void Run(bool historicalOptional)
        {
            if (historicalOptional)
            {
                Assert.IsNull(SampleModelFactory.Payload().Properties);
            }
            else
            {
                Assert.AreEqual(0, SampleModelFactory.Payload().Value);
            }
            Assert.IsNull(SampleModelFactory.Payload((int?)null).Properties);
            Assert.AreEqual(0, SampleModelFactory.Payload(0).Value);
            Assert.AreEqual(37, SampleModelFactory.Payload((int?)37).Value);
        }
    }
}
