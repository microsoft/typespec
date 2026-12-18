// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
using System.Linq;
using NUnit.Framework;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewMappedAccessorRuntime
    {
        public static void Run(string name)
        {
            var type = typeof(ReviewMappedAccessorRuntime).Assembly.GetType("Sample.Models." + name);
            var ctor = type.GetConstructors().Single();
            var parameter = ctor.GetParameters().Single();
            var value = parameter.ParameterType == typeof(string) ? (object)"retained" : Activator.CreateInstance(parameter.ParameterType, "retained");
            Assert.IsNotNull(ctor.Invoke(new[] { value }));
        }
    }
}
