// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class HistoricalUnflattenedFactoryRuntime
    {
        public static void Run(bool chained, bool flattenedOwner)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" &&
                method.GetParameters().Length == 2 && method.GetParameters()[0].ParameterType == typeof(RestoreState?));
            Payload Create(RestoreState? state, string sibling) => (Payload)factory.Invoke(null, new object[] { state, sibling });
            var expected = chained ? RestoreState.Enabled : RestoreState.Locked;
            var model = Create(expected, "kept");
            Assert.AreEqual("kept", model.Sibling);
            foreach (var format in new[] { "W", "J" })
            {
                using var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions(format)));
                var root = flattenedOwner ? json.RootElement.GetProperty("properties") : json.RootElement;
                var wrapper = root.GetProperty(chained ? "featureSettings" : "immutabilitySettings");
                var state = chained ? wrapper.GetProperty("crossSubscriptionRestoreSettings").GetProperty("state") : wrapper.GetProperty("state");
                Assert.AreEqual(expected.ToString(), state.GetString());

                using var absent = JsonDocument.Parse(((IPersistableModel<Payload>)Create(null, "kept")).Write(new ModelReaderWriterOptions(format)));
                var absentRoot = flattenedOwner ? absent.RootElement.GetProperty("properties") : absent.RootElement;
                Assert.IsFalse(absentRoot.TryGetProperty(chained ? "featureSettings" : "immutabilitySettings", out _));
            }
        }
    }
}
