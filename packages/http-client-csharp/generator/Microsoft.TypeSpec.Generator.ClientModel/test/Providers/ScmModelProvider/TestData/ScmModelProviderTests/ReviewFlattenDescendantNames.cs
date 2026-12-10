// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewDescendantRuntime
    {
        public static void Run(bool explicitFlatten, string shape)
        {
            var flattened = shape == "independent";
            object first = flattened ? "parent" : new Details("parent");
            var instance = Activator.CreateInstance(typeof(Grandchild), first, "child");
            var parent = (Parent)instance;
            Assert.AreEqual("parent", flattened ? typeof(Parent).GetProperty(explicitFlatten ? "Name" : "DetailsName").GetValue(parent) : parent.Details.Name);
            var childProperty = shape == "independent" ? "Other" : explicitFlatten ? "Name" : "DetailsName";
            Assert.AreEqual("child", instance.GetType().GetProperty(childProperty).GetValue(instance));
            var json = ((IPersistableModel<Parent>)parent).Write(new ModelReaderWriterOptions("W")).ToString();
            Assert.That(json, Does.Contain("\"details\":{\"name\":\"parent\"}"));
        }
    }
}
