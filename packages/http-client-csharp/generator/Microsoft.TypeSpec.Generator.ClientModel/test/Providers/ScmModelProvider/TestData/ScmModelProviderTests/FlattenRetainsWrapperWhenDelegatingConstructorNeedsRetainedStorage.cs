// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class RetainedStorageDelegatingRuntime
    {
        public static void Run()
        {
            Assert.IsNull(new CapacityModel().Capacity);
        }
    }
}