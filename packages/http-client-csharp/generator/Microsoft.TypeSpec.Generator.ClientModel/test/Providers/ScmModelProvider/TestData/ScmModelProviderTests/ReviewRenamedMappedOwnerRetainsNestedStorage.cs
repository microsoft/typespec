// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
using System.ClientModel.Primitives;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewRenamedOwnerRuntime
    {
        public static void Run(string name, bool nested)
        {
            var type = typeof(ReviewRenamedOwnerRuntime).Assembly.GetType("Sample.Models." + name);
            var constructor = type.GetConstructors().Single();
            Assert.AreEqual(typeof(Details), constructor.GetParameters().Single().ParameterType);
            var instance = constructor.Invoke(new object[] { new Details("retained") });
            var property = type.GetProperty(nested ? "WireDetails" : "Details", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.AreEqual("retained", ((Details)property.GetValue(instance)).Value);
            property.SetValue(instance, new Details("changed"));
            Assert.AreEqual("changed", ((Details)property.GetValue(instance)).Value);
        }
    }
}
