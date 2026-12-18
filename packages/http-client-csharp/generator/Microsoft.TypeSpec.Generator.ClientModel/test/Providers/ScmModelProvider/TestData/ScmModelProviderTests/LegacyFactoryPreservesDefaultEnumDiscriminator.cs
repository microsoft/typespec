// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Reflection;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class DefaultDiscriminatorRuntime
    {
        public static void Run()
        {
            var values = new[] { SampleModelFactory.DiscriminatorModel(), SampleModelFactory.DiscriminatorModel(null), SampleModelFactory.DiscriminatorModel("Known") };
            var property = typeof(DiscriminatorModel).GetProperty("Kind", BindingFlags.Instance | BindingFlags.NonPublic);
            var expected = property.GetValue(new UnknownDiscriminatorModel(default, null));
            Assert.AreEqual(expected, property.GetValue(values[0]));
            Assert.AreEqual(expected, property.GetValue(values[1]));
            Assert.AreEqual("Known", property.GetValue(values[2]).ToString());
        }
    }
}
