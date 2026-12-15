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

    public static class HistoricalNullableDirectRuntime
    {
        public static void Run()
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" && method.GetParameters().Length == 3);
            foreach (var value in new int?[] { null, 0, 37 })
            {
                var model = (Payload)factory.Invoke(null, new object[] { value, "kept", null });
                Assert.AreEqual(value.GetValueOrDefault(), model.ETag);
                Assert.AreEqual("kept", model.Name);
            }
        }
    }
}
