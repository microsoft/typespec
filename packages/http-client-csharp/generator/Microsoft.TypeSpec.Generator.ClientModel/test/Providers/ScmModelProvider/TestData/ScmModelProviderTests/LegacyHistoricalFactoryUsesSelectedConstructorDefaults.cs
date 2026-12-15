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

    public static class HistoricalConstructorRuntime
    {
        public static void Run(bool optionalConstructor)
        {
            var name = optionalConstructor ? "OptionalPayload" : "Payload";
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == name && method.GetParameters().Length == 1);
            var model = factory.Invoke(null, new object[] { "kept" });
            Assert.AreEqual("kept", model.GetType().GetProperty("Name").GetValue(model));
            Assert.IsNull(model.GetType().GetProperty("Description").GetValue(model));
        }
    }
}
