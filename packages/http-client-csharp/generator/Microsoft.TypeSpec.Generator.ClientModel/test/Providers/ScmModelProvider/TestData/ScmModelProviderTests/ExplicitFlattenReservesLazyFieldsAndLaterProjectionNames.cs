// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class SequentialLazyNamesRuntime
    {
        public static void Run(string alias, bool secondProjected)
        {
            var instance = new Payload();
            instance.Items.Add("first");
            instance.OtherItems.Add("third");
            if (secondProjected)
            {
                typeof(Payload).GetProperty(alias).SetValue(instance, "kept");
            }
            else
            {
                var nested = new SecondDetails();
                typeof(SecondDetails).GetProperty(alias).SetValue(nested, "kept");
                instance.Second = nested;
            }

            var wire = ((IPersistableModel<Payload>)instance).Write(new ModelReaderWriterOptions("W"));
            using var json = JsonDocument.Parse(wire.ToString());
            Assert.That(json.RootElement.GetProperty("first").GetProperty("items")[0].GetString(), Is.EqualTo("first"));
            Assert.That(json.RootElement.GetProperty("second").GetProperty("value").GetString(), Is.EqualTo("kept"));
            Assert.That(json.RootElement.GetProperty("third").GetProperty("otherItems")[0].GetString(), Is.EqualTo("third"));
        }
    }
}
