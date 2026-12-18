// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class DelegatingConstructorRuntime
    {
        public static void Run()
        {
            var empty = new CapacityModel();
            Assert.IsNull(empty.Size);
            var options = new ModelReaderWriterOptions("W");
            Assert.AreEqual("{\"capacity\":null}", ((IPersistableModel<CapacityModel>)empty).Write(options).ToString());
            var populated = new CapacityModel(31L);
            Assert.AreEqual(31L, populated.Size);
            Assert.AreEqual("{\"capacity\":{\"size\":31}}", ((IPersistableModel<CapacityModel>)populated).Write(options).ToString());
        }
    }
}
