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

    public static class PublishedFactoryRuntime
    {
        public static void Run(string shape)
        {
            var methods = typeof(SampleModelFactory).GetMethods().Where(m => m.Name == nameof(CapacityModel)).ToArray();
            Assert.AreEqual(shape == "both" ? 2 : 1, methods.Length);
            var method = methods.Single(m => m.GetParameters()[0].ParameterType == typeof(CapacityState));
            var model = (CapacityModel)method.Invoke(null, new object[] { new CapacityState("ready") });
            Assert.AreEqual(new CapacityState("ready"), model.State);
            Assert.AreEqual("{\"capacity\":{\"state\":\"ready\"}}", ((IPersistableModel<CapacityModel>)model).Write(new ModelReaderWriterOptions("W")).ToString());
            if (shape == "both")
            {
                var nullable = methods.Single(m => m.GetParameters()[0].ParameterType == typeof(CapacityState?));
                Assert.AreEqual("{}", ((IPersistableModel<CapacityModel>)(CapacityModel)nullable.Invoke(null, new object[] { null })).Write(new ModelReaderWriterOptions("W")).ToString());
            }
        }
    }
}
