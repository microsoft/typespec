// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewConstructorRuntime
    {
        public static void Run(string name, bool required)
        {
            var model = (Payload)Activator.CreateInstance(typeof(Payload), required ? new object[] { "retained" } : Array.Empty<object>());
            var alias = typeof(Payload).GetProperty(name);
            if (required)
            {
                Assert.AreEqual("retained", alias.GetValue(model));
            }
            else
            {
                alias.SetValue(model, "retained");
            }
            var options = new ModelReaderWriterOptions("W");
            var json = ((IPersistableModel<Payload>)model).Write(options);
            Assert.That(json.ToString(), Does.Contain("\"details\":{\"settings\":{\"value\":\"retained\"}}"));
        }
    }
}
