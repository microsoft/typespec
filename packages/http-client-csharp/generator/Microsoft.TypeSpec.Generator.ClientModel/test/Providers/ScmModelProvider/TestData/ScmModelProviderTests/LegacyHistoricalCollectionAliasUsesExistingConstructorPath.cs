// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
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

    public static class HistoricalCollectionAliasRuntime
    {
        public static void Run()
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" &&
                method.GetParameters().Length == 2 && method.GetParameters()[0].Name == "legacyValues");
            Payload Create(IEnumerable<string> values) => (Payload)factory.Invoke(null, new object[] { values, 17 });
            var supplied = CallerValues();
            Assert.IsFalse(supplied is IList<string>, "Exercise the factory input contract, not just assignable IList storage.");
            foreach (var values in new[] { supplied, Array.Empty<string>() })
            {
                var expected = values.ToArray();
                var model = Create(values);
                Assert.IsNotNull(model.Settings, "A supplied collection, including empty, must retain settings presence.");
                CollectionAssert.AreEqual(expected, model.LegacyValues);
                CollectionAssert.AreEqual(expected, model.Items);
                foreach (var format in new[] { "W", "J" })
                {
                    var options = new ModelReaderWriterOptions(format);
                    var data = ((IPersistableModel<Payload>)model).Write(options);
                    using var json = JsonDocument.Parse(data);
                    CollectionAssert.AreEqual(expected, json.RootElement.GetProperty("settings").GetProperty("items")
                        .EnumerateArray().Select(item => item.GetString()).ToArray());
                    var restored = ((IPersistableModel<Payload>)model).Create(data, options);
                    CollectionAssert.AreEqual(expected, restored.LegacyValues);
                }
            }

            var absent = Create(null);
            Assert.IsNull(absent.Settings, "The unrelated retired argument must not materialize an absent collection wrapper.");
            Assert.IsNull(absent.LegacyValues);
            Assert.IsNull(absent.Settings, "Reading the compatibility alias must not create storage.");
            foreach (var format in new[] { "W", "J" })
            {
                Assert.AreEqual("{}", ((IPersistableModel<Payload>)absent).Write(new ModelReaderWriterOptions(format)).ToString());
            }
        }

        private static IEnumerable<string> CallerValues()
        {
            yield return "first";
            yield return "second";
        }
    }
}
