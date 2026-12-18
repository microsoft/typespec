// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#pragma warning disable SCME0001
using System;
using System.ClientModel.Primitives;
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

    public static class DynamicFlattenRuntime
    {
        public static void Run(bool dynamicOwner, bool inherited)
        {
            var constructor = typeof(DynamicPayload).GetConstructors()[0];
            var model = (DynamicPayload)constructor.Invoke(inherited ? new object[] { "base", "original" } : new object[] { "original" });
            Assert.AreEqual("original", model.Value);
            model.Value = "updated";
            var options = new ModelReaderWriterOptions("J");
            var data = ((IPersistableModel<DynamicPayload>)model).Write(options);
            using (var json = JsonDocument.Parse(data))
            {
                Assert.AreEqual("updated", json.RootElement.GetProperty("details").GetProperty("value").GetString());
            }
            var read = ((IPersistableModel<DynamicPayload>)model).Create(data, options);
            Assert.AreEqual("updated", read.Value);
            var details = (DynamicDetails)typeof(DynamicPayload).GetProperty("Details", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(read);
            details.Patch.Set("$.value"u8, "inner-patch");
            Assert.AreEqual(details.Value, read.Value, "The projected getter must retain the canonical typed getter semantics.");
            using (var patched = JsonDocument.Parse(((IPersistableModel<DynamicPayload>)read).Write(options)))
            {
                Assert.AreEqual("inner-patch", patched.RootElement.GetProperty("details").GetProperty("value").GetString());
            }
            if (dynamicOwner)
            {
                var patchProperty = typeof(DynamicPayload).GetProperty("Patch");
                Assert.IsNotNull(patchProperty);
                Assert.AreEqual(inherited ? "DynamicBase" : "DynamicPayload", patchProperty.DeclaringType.Name);
                var patch = (JsonPatch)patchProperty.GetValue(read);
                patch.Set("$.details.value"u8, "outer-patch");
                Assert.AreEqual(details.Value, read.Value);
                patch.Set("$.details.custom"u8, 19);
                read.Value = "setter-after-patch";
                Assert.AreEqual("setter-after-patch", read.Value);
                using var changed = JsonDocument.Parse(((IPersistableModel<DynamicPayload>)read).Write(options));
                Assert.AreEqual("outer-patch", changed.RootElement.GetProperty("details").GetProperty("value").GetString(),
                    "JsonPatch overrides typed storage, including later setter values, exactly as on an unflattened model.");
                Assert.AreEqual(19, changed.RootElement.GetProperty("details").GetProperty("custom").GetInt32());
                Assert.IsFalse(changed.RootElement.TryGetProperty("value", out _), "Projection must not create a root wire property.");
            }
            var factory = typeof(SampleModelFactory).GetMethod("DynamicPayload");
            var arguments = factory.GetParameters();
            var values = new object[arguments.Length];
            for (var index = 0; index < values.Length; index++)
            {
                values[index] = arguments[index].Name == "value" ? "factory" : arguments[index].Name == "name" ? "factory-base" : arguments[index].DefaultValue;
            }
            var created = (DynamicPayload)factory.Invoke(null, values);
            Assert.AreEqual("factory", created.Value);
            using var factoryJson = JsonDocument.Parse(((IPersistableModel<DynamicPayload>)created).Write(options));
            Assert.AreEqual("factory", factoryJson.RootElement.GetProperty("details").GetProperty("value").GetString());
        }
    }
}
