// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Text.Json;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class InheritedFlattenRuntime
    {
        public static void Run(bool optional)
        {
            var constructor = typeof(Child).GetConstructor(optional ? new[] { typeof(string) } : new[] { typeof(string), typeof(string) })!;
            var model = (Child)constructor.Invoke(optional ? new object[] { "base-value" } : new object[] { "base-value", "own-value" });
            if (model.AlertsValue != "base-value" || model.LogsValue != (optional ? null : "own-value"))
            {
                throw new InvalidOperationException("Inherited and own flattened constructor values must bind independently.");
            }
            model.LogsValue = "assigned";
            var options = new ModelReaderWriterOptions("J");
            using var json = JsonDocument.Parse(((IPersistableModel<Child>)model).Write(options));
            if (json.RootElement.GetProperty("alerts").GetProperty("value").GetString() != "base-value" ||
                json.RootElement.GetProperty("logs").GetProperty("value").GetString() != "assigned")
            {
                throw new InvalidOperationException("Own setter must preserve inherited wire values.");
            }
            var roundTrip = ((IPersistableModel<Child>)model).Create(((IPersistableModel<Child>)model).Write(options), options);
            if (roundTrip.AlertsValue != "base-value" || roundTrip.LogsValue != "assigned")
            {
                throw new InvalidOperationException("Inherited and own projections must round-trip.");
            }
        }
    }
}
