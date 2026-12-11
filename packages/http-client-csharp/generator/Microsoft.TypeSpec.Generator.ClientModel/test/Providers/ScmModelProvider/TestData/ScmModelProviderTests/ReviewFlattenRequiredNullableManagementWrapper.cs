// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewNullableRuntime
    {
        public static void Run(string name, bool collection)
        {
            var model = new Payload();
            var alias = typeof(Payload).GetProperty(name);
            if (collection && alias.CanWrite)
            {
                alias.SetValue(model, new List<string> { "retained" });
            }
            else if (collection)
            {
                ((IList<string>)alias.GetValue(model)).Add("retained");
            }
            else
            {
                alias.SetValue(model, "retained");
            }
            var options = new ModelReaderWriterOptions("W");
            var persistable = (IPersistableModel<Payload>)model;
            var json = persistable.Write(options);
            Assert.That(json.ToString(), Does.Contain("retained"));
            var roundtrip = persistable.Create(json, options);
            if (collection)
            {
                Assert.That((IList<string>)alias.GetValue(roundtrip), Is.EqualTo(new[] { "retained" }));
            }
            else
            {
                Assert.AreEqual("retained", alias.GetValue(roundtrip));
            }
        }
    }
}
