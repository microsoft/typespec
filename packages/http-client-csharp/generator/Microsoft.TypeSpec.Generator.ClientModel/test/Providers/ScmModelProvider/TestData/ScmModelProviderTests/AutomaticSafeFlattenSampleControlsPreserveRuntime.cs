// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class SafeFlattenPolicyRuntime
    {
        public static void Run(string shape, bool enabled)
        {
            var flattened = enabled && (shape == "Plain" || shape == "StaticHelper");
            var type = typeof(Payload);
            var innerType = type.Assembly.GetType("Sample.Models." + shape + "Details");
            var constructor = type.GetConstructors().Single();
            var parameter = constructor.GetParameters().Single();
            Assert.AreEqual(flattened ? "detailsValue" : "details", parameter.Name);
            Assert.AreEqual(flattened ? typeof(int) : innerType, parameter.ParameterType);
            Assert.AreEqual(flattened, type.GetProperty("Details") == null);
            Assert.AreEqual(flattened, type.GetProperty("DetailsValue") != null);
            Assert.IsNull(type.GetProperty("Name"), "An unmarked multi-leaf wrapper must stay nested.");
            Assert.IsNull(type.GetProperty("Value"));

            object Argument() => flattened ? (object)42 : Activator.CreateInstance(innerType,
                shape == "Multiple" ? new object[] { 42, "keep" } : new object[] { 42 });
            var constructed = (Payload)constructor.Invoke(new[] { Argument() });
            var factory = typeof(SampleModelFactory).GetMethod("Payload");
            var factoryParameter = factory.GetParameters().Single();
            Assert.AreEqual(parameter.Name, factoryParameter.Name);
            Assert.AreEqual(parameter.ParameterType, factoryParameter.ParameterType);
            Assert.IsTrue(factoryParameter.HasDefaultValue);
            var created = (Payload)factory.Invoke(null, new[] { Argument() });
            var defaults = (Payload)factory.Invoke(null, new[] { factoryParameter.DefaultValue });
            var options = new ModelReaderWriterOptions("W");
            var responseJson = shape == "Multiple"
                ? "{\"details\":{\"value\":42,\"name\":\"keep\"}}"
                : "{\"details\":{\"value\":42}}";
            var response = ((IPersistableModel<Payload>)defaults).Create(BinaryData.FromString(responseJson), options);
            foreach (var model in new[] { constructed, created, response })
            {
                var owner = flattened ? model : type.GetProperty("Details").GetValue(model);
                var property = owner.GetType().GetProperty(flattened ? "DetailsValue" : "Value");
                Assert.AreEqual(typeof(int), property.PropertyType);
                Assert.AreEqual(42, property.GetValue(owner));
                var sibling = owner.GetType().GetProperty("Sibling", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.AreEqual(shape == "InternalSibling" || shape == "PrivateSibling", sibling != null);
                if (sibling != null)
                {
                    Assert.AreEqual(shape == "PrivateSibling", sibling.GetMethod.IsPrivate);
                    sibling.SetValue(owner, 99);
                }
                property.SetValue(owner, -7);
                if (sibling != null)
                {
                    Assert.AreEqual(99, sibling.GetValue(owner), "Updating the leaf must retain independent custom state.");
                }
                if (shape == "Multiple")
                {
                    Assert.AreEqual("keep", owner.GetType().GetProperty("Name").GetValue(owner));
                    owner.GetType().GetProperty("Name").SetValue(owner, "updated");
                }
                var expected = shape == "Multiple"
                    ? "{\"details\":{\"value\":-7,\"name\":\"updated\"}}"
                    : "{\"details\":{\"value\":-7}}";
                var json = ((IPersistableModel<Payload>)model).Write(options);
                Assert.AreEqual(expected, json.ToString());
                var roundTrip = ((IPersistableModel<Payload>)defaults).Create(json, options);
                var roundTripOwner = flattened ? roundTrip : type.GetProperty("Details").GetValue(roundTrip);
                Assert.AreEqual(-7, property.GetValue(roundTripOwner));
                Assert.AreEqual(expected, ((IPersistableModel<Payload>)roundTrip).Write(options).ToString());
            }
            if (shape == "StaticHelper")
            {
                var helper = innerType.GetProperty("Helper", BindingFlags.Static | BindingFlags.Public);
                Assert.IsNotNull(helper, "The ignored static customization must actually be compiled.");
                Assert.AreEqual(17, helper.GetValue(null));
            }
        }
    }
}
