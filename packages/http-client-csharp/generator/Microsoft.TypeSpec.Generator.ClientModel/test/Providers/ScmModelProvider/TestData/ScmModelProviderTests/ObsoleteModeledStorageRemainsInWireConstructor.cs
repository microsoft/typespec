// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ClientModel.Primitives;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class ObsoleteWireRuntime
    {
        public static void Run(bool multipleLeaves)
        {
            Assert.IsNull(typeof(ProgressModel).GetProperty("OldPropertyName"));
            var supplied = new Step(73L) { Size = 17L };
            if (multipleLeaves)
            {
                typeof(Step).GetProperty("Other").SetValue(supplied, "retained");
            }
            var constructor = typeof(ProgressModel).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(Step), typeof(IDictionary<string, BinaryData>) }, null);
            var instance = (ProgressModel)constructor.Invoke(new object[] { supplied, null });
            Assert.AreSame(supplied, typeof(ProgressModel).GetProperty("Progress", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(instance));
            var data = ((IPersistableModel<ProgressModel>)instance).Write(new ModelReaderWriterOptions("W"));
            using var json = JsonDocument.Parse(data);
            var body = json.RootElement.GetProperty("progress");
            Assert.AreEqual(73L, body.GetProperty("oldPropertyName").GetInt64());
            Assert.AreEqual(17L, body.GetProperty("size").GetInt64());
            if (multipleLeaves)
            {
                Assert.AreEqual("retained", body.GetProperty("other").GetString());
            }
            var read = ((IPersistableModel<ProgressModel>)instance).Create(data, new ModelReaderWriterOptions("J"));
            Assert.AreEqual(data.ToString(), ((IPersistableModel<ProgressModel>)read).Write(new ModelReaderWriterOptions("W")).ToString());
            typeof(ProgressModel).GetProperty("Size").SetValue(read, 29L);
            using var changed = JsonDocument.Parse(((IPersistableModel<ProgressModel>)read).Write(new ModelReaderWriterOptions("W")));
            Assert.AreEqual(73L, changed.RootElement.GetProperty("progress").GetProperty("oldPropertyName").GetInt64(),
                "Updating a promoted leaf must not discard independent obsolete modeled storage.");
        }
    }
}
