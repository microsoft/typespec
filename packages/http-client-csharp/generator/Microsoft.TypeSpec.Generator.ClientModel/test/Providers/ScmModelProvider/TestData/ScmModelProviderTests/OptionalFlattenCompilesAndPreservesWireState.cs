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
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class OptionalFlattenRuntime
    {
        public static void Run(bool safe, bool nullableWrapper, bool optionalInner, bool nullableInner, bool optionalOuter)
        {
            Check<ScalarPayload>(42, -7, "42", "-7", safe, nullableWrapper, optionalInner, nullableInner, optionalOuter);
            Check<FixedPayload>(State.Ready, State.Busy, "\"ready\"", "\"busy\"", safe, nullableWrapper, optionalInner, nullableInner, optionalOuter);
            Check<ExtensiblePayload>(ExtensibleState.Ready, new ExtensibleState("future"), "\"ready\"", "\"future\"", safe, nullableWrapper, optionalInner, nullableInner, optionalOuter);
        }

        private static void Check<T>(object value, object responseValue, string wireValue, string responseWire,
            bool safe, bool nullableWrapper, bool optionalInner, bool nullableInner, bool optionalOuter) where T : class
        {
            var property = typeof(T).GetProperty(safe ? "DetailsValue" : "Value");
            Assert.IsNotNull(Nullable.GetUnderlyingType(property.PropertyType));
            Assert.IsNull(typeof(T).GetProperty("Details"));
            var constructor = typeof(T).GetConstructors().Single();
            var requiredParameter = !optionalInner && (nullableWrapper || nullableInner);
            Assert.AreEqual(requiredParameter ? 1 : 0, constructor.GetParameters().Length);
            var constructed = (T)constructor.Invoke(requiredParameter ? new[] { value } : Array.Empty<object>());
            if (!requiredParameter)
            {
                Assert.IsNull(property.GetValue(constructed));
                property.SetValue(constructed, value);
            }
            else
            {
                Assert.AreEqual(safe ? "detailsValue" : "value", constructor.GetParameters()[0].Name);
                Assert.AreEqual(property.PropertyType, constructor.GetParameters()[0].ParameterType);
                Assert.IsNull(property.GetValue(constructor.Invoke(new object[] { null })));
            }
            var factory = typeof(SampleModelFactory).GetMethod(typeof(T).Name);
            Assert.AreEqual(safe ? "detailsValue" : "value", factory.GetParameters()[0].Name);
            Assert.AreEqual(property.PropertyType, factory.GetParameters()[0].ParameterType);
            var created = (T)factory.Invoke(null, new[] { value, "keep" });
            var defaults = (T)factory.Invoke(null, factory.GetParameters().Select(p => p.DefaultValue).ToArray());
            Assert.IsNull(property.GetValue(defaults), "Default factories must not invent a scalar/wrapper.");
            var options = new ModelReaderWriterOptions("W");
            var absentJson = nullableWrapper ? "{\"details\":null}" : optionalOuter ? "{}" : nullableInner ? "{\"details\":{\"settings\":null}}" : optionalInner ? "{\"details\":{}}" : "{}";
            AssertJson(absentJson, ((IPersistableModel<T>)defaults).Write(options));
            foreach (var model in new[] { constructed, created })
            {
                Assert.AreEqual(value, property.GetValue(model));
                typeof(T).GetProperty("Sibling").SetValue(model, "keep");
                var json = ((IPersistableModel<T>)model).Write(options);
                AssertJson("{\"details\":{\"settings\":{\"value\":" + wireValue + "}},\"sibling\":\"keep\"}", json);
                var read = ((IPersistableModel<T>)defaults).Create(json, options);
                Assert.AreEqual(value, property.GetValue(read));
                property.SetValue(read, null);
                Assert.IsNull(property.GetValue(read));
                Assert.AreEqual("keep", typeof(T).GetProperty("Sibling").GetValue(read), "Clearing must not discard siblings.");
                var cleared = ((IPersistableModel<T>)read).Write(options);
                AssertJson(absentJson[..^1] + (absentJson == "{}" ? "" : ",") + "\"sibling\":\"keep\"}", cleared);
                property.SetValue(read, responseValue);
                Assert.AreEqual(responseValue, property.GetValue(read));
                AssertJson("{\"details\":{\"settings\":{\"value\":" + responseWire + "}},\"sibling\":\"keep\"}",
                    ((IPersistableModel<T>)read).Write(options));
                typeof(T).GetProperty("Sibling").SetValue(model, null);
                property.SetValue(model, null);
                AssertJson(absentJson, ((IPersistableModel<T>)model).Write(options));
            }
            var missing = ((IPersistableModel<T>)defaults).Create(BinaryData.FromString(absentJson), options);
            Assert.IsNull(property.GetValue(missing), "A missing wrapper is null, not the scalar's CLR default.");
            AssertJson(absentJson, ((IPersistableModel<T>)missing).Write(options));
            property.SetValue(missing, null);
            AssertJson(absentJson, ((IPersistableModel<T>)missing).Write(options));
            if (optionalOuter || nullableWrapper && optionalInner)
            {
                // A present parent with a missing child must not collapse to a missing/null parent.
                var empty = ((IPersistableModel<T>)defaults).Create(BinaryData.FromString("{\"details\":{}}"), options);
                Assert.IsNull(property.GetValue(empty));
                AssertJson("{\"details\":{}}", ((IPersistableModel<T>)empty).Write(options));
            }
            property.SetValue(missing, value);
            Assert.AreEqual(value, property.GetValue(missing));
            AssertJson("{\"details\":{\"settings\":{\"value\":" + wireValue + "}}}", ((IPersistableModel<T>)missing).Write(options));
            var response = ((IPersistableModel<T>)defaults).Create(BinaryData.FromString("{\"details\":{\"settings\":{\"value\":" + responseWire + "}}}"), options);
            Assert.AreEqual(responseValue, property.GetValue(response));
            AssertJson("{\"details\":{\"settings\":{\"value\":" + responseWire + "}}}", ((IPersistableModel<T>)response).Write(options));
        }

        private static void AssertJson(string expected, BinaryData actual)
        {
            using var expectedDocument = JsonDocument.Parse(expected);
            using var actualDocument = JsonDocument.Parse(actual);
            Assert.AreEqual(expectedDocument.RootElement.GetRawText(), actualDocument.RootElement.GetRawText());
        }
    }
}
