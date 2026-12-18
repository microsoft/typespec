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
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewDelegatingRuntime
    {
        public static void Run(bool nested)
        {
            var empty = new Payload();
            var constructor = typeof(Payload).GetConstructors().Single(c => c.GetParameters().Length == 1);
            Assert.AreEqual(nested ? typeof(Details) : typeof(int?), constructor.GetParameters()[0].ParameterType);
            var instance = (Payload)constructor.Invoke(new[] { nested ? (object)new Details(17) : 17 });
            var json = ((IPersistableModel<Payload>)instance).Write(new ModelReaderWriterOptions("W"));
            using var document = JsonDocument.Parse(json.ToString());
            Assert.AreEqual(17, document.RootElement.GetProperty("details").GetProperty("value").GetInt32());
            Assert.IsNotNull(((IPersistableModel<Payload>)empty).Write(new ModelReaderWriterOptions("W")));
        }
    }
}
