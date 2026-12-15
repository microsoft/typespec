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

    public static class IncompatibleMappedWrapperRuntime
    {
        public static void Run(string name, string shape)
        {
            var owner = typeof(SampleContext).Assembly.GetType("Sample.Models." + name);
            Assert.IsNotNull(owner);
            var expected = shape == "object" ? typeof(object) : shape == "string" ? typeof(string) : typeof(Details);
            Assert.AreEqual(expected, owner.GetProperty("Details").PropertyType);
        }
    }
}
