// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class SerializerReservationRuntime
    {
        public static void Run(string memberName, bool chained)
        {
            var model = (Payload)Create(typeof(Payload));
            foreach (var format in new[] { "W", "J" })
            {
                var options = new ModelReaderWriterOptions(format);
                var data = ((IPersistableModel<Payload>)model).Write(options);
                using var json = JsonDocument.Parse(data);
                var wire = json.RootElement.GetProperty("details");
                if (chained)
                {
                    wire = wire.GetProperty("inner");
                }
                Assert.AreEqual("wire-value", wire.EnumerateObject().Single().Value.GetString());
                var read = ((IPersistableModel<Payload>)model).Create(data, options);
                Assert.AreEqual(data.ToString(), ((IPersistableModel<Payload>)read).Write(options).ToString());
            }
        }

        private static object Create(Type type)
        {
            if (type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
            {
                var element = type.GetGenericArguments().Single();
                var values = Array.CreateInstance(element, 1);
                values.SetValue(Create(element), 0);
                return values;
            }
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == type.Name);
            return factory.Invoke(null, factory.GetParameters().Select(parameter => parameter.ParameterType == typeof(string)
                ? (object)"wire-value" : Create(parameter.ParameterType)).ToArray());
        }
    }
}
