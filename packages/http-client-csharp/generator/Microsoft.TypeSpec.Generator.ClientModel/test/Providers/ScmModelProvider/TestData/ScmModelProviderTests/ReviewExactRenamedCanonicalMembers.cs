// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
using System.ClientModel.Primitives;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewExactRuntime
    {
        public static void Run()
        {
            var instance = new Payload { Renamed = "lower", Foo = "upper" };
            using var json = JsonDocument.Parse(((IPersistableModel<Payload>)instance).Write(new ModelReaderWriterOptions("W")).ToString());
            Assert.AreEqual("lower", json.RootElement.GetProperty("foo").GetString());
            Assert.AreEqual("upper", json.RootElement.GetProperty("Foo").GetString());
            var read = ((IPersistableModel<Payload>)instance).Create(BinaryData.FromString("{\"foo\":\"one\",\"Foo\":\"two\"}"), new ModelReaderWriterOptions("J"));
            Assert.AreEqual("one", read.Renamed);
            Assert.AreEqual("two", read.Foo);
        }
    }
}
