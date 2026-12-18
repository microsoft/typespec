// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class UnflattenedFactoryRuntime
    {
        public static void Run()
        {
            foreach (var value in new[] { SampleModelFactory.Payload(), SampleModelFactory.Payload(null, null) })
            {
                Assert.IsEmpty(value.Values);
                Assert.IsEmpty(value.Tags);
                Assert.AreEqual("{\"values\":[]}", ((IPersistableModel<Payload>)value).Write(new ModelReaderWriterOptions("W")).ToString());
            }

            var values = new List<string> { "caller-value" };
            var tags = new Dictionary<string, string> { ["key"] = "caller-tag" };
            var populated = SampleModelFactory.Payload(values, tags);
            Assert.AreEqual(values, populated.Values);
            Assert.AreNotSame(values, populated.Values);
            Assert.AreSame(tags, populated.Tags);
            values.Add("not-copied");
            Assert.AreEqual(new[] { "caller-value" }, populated.Values);
            Assert.AreEqual("{\"values\":[\"caller-value\"],\"tags\":{\"key\":\"caller-tag\"}}",
                ((IPersistableModel<Payload>)populated).Write(new ModelReaderWriterOptions("W")).ToString());

            var empty = SampleModelFactory.Payload(Array.Empty<string>(), new Dictionary<string, string>());
            Assert.IsEmpty(empty.Values);
            Assert.IsEmpty(empty.Tags);
        }
    }
}
