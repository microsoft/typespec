// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Linq;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class RejectedHistoricalAliasRuntime
    {
        public static void Run(bool ambiguous)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" &&
                method.GetParameters().Any(parameter => parameter.Name == "retired"));
            var cases = ambiguous
                ? new (object First, object Second)[] { ("first", "second"), ("first", null), (null, "second"), (null, null) }
                : new (object First, object Second)[] { (new Uri("https://example.test/rejected"), null), (null, null) };
            foreach (var values in cases)
            {
                Payload.AliasSetterCalls = 0;
                var arguments = factory.GetParameters().Select(parameter => parameter.Name switch
                {
                    "legacyValue" or "firstValue" => values.First,
                    "secondValue" => values.Second,
                    "retired" => (object)17,
                    _ => throw new InvalidOperationException(parameter.Name)
                }).ToArray();
                var model = (Payload)factory.Invoke(null, arguments);
                Assert.Multiple(() =>
                {
                    Assert.AreEqual(0, Payload.AliasSetterCalls,
                        "Rejected metadata must never invoke a custom setter, even when only one conflicting value is supplied.");
                    Assert.IsNull(model.Settings, "Rejected values must not materialize their wire wrapper.");
                    foreach (var format in new[] { "W", "J" })
                    {
                        Assert.AreEqual("{}", ((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions(format)).ToString());
                    }
                });
            }
        }
    }
}
