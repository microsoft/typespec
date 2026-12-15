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

    public static class HistoricalMissingCollectionRuntime
    {
        public static void Run(string shape)
        {
            var methods = typeof(SampleModelFactory).GetMethods().Where(method => method.Name == "Payload").ToArray();
            var historical = methods.Single(method => method.GetParameters().Length == 1);
            var model = (Payload)historical.Invoke(null, new object[] { "kept" });
            Assert.AreEqual("kept", model.Name);
            var values = typeof(Payload).GetProperty("Values").GetValue(model);
            if (shape is "flattened" or "read-only")
            {
                Assert.IsNull(values);
            }
            else
            {
                Assert.IsNotNull(values);
                Assert.IsTrue((bool)values.GetType().GetProperty("IsUndefined").GetValue(values));
            }

            var current = methods.Single(method => method.GetParameters().Length == 2);
            var arguments = current.GetParameters().Select(parameter => parameter.Name == "name" ? (object)"current" : null).ToArray();
            var currentModel = (Payload)current.Invoke(null, arguments);
            var currentValues = typeof(Payload).GetProperty("Values").GetValue(currentModel);
            Assert.IsNotNull(currentValues);
            Assert.IsNull(currentValues.GetType().GetProperty("IsUndefined"));
        }
    }
}
