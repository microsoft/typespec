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

    public static class HistoricalConstructorRuntime
    {
        public static void Run(bool safe, bool nullable, bool wrapperRequired)
        {
            var type = typeof(CapacityModel);
            var numberType = nullable ? typeof(long?) : typeof(long);
            var skuType = type.Assembly.GetType("Sample.Models.CapacitySku");
            var signature = safe ? new[] { typeof(string), numberType } : new[] { typeof(string), skuType, numberType, numberType };
            var ctor = type.GetConstructor(signature);
            Assert.IsNotNull(ctor);
            Assert.AreEqual("location", ctor.GetParameters()[0].Name);
            object sku = safe ? null : Activator.CreateInstance(skuType, new object[] { "Premium" });
            var instance = (CapacityModel)ctor.Invoke(safe ? new object[] { "westus", 31L } : new object[] { "westus", sku, 23L, 41L });
            Assert.AreEqual("westus", type.GetProperty("Location").GetValue(instance));
            var names = safe ? new[] { "CapacitySize" } : new[] { "BaseSizeTiB", "ExtendedCapacitySizeTiB" };
            var values = safe ? new[] { 31L } : new[] { 23L, 41L };
            for (int i = 0; i < names.Length; i++)
            {
                Assert.AreEqual(values[i], type.GetProperty(names[i]).GetValue(instance));
            }
            if (!safe)
            {
                Assert.AreSame(sku, type.GetProperty("Sku").GetValue(instance));
                Assert.IsTrue(type.GetConstructors().Any(c => c.GetParameters().Length == (wrapperRequired ? 2 : 1)));
            }
            using var json = JsonDocument.Parse(((IPersistableModel<CapacityModel>)instance).Write(new ModelReaderWriterOptions("W")));
            var capacity = json.RootElement.GetProperty("capacity");
            Assert.AreEqual(values[0], capacity.GetProperty(safe ? "size" : "baseSizeTiB").GetInt64());
            if (!safe)
            {
                Assert.AreEqual(41L, capacity.GetProperty("extendedCapacitySizeTiB").GetInt64());
            }
            if (nullable)
            {
                var omitted = ctor.Invoke(safe ? new object[] { "westus", null } : new object[] { "westus", sku, null, null });
                foreach (var name in names)
                {
                    Assert.IsNull(type.GetProperty(name).GetValue(omitted));
                }
            }
        }
    }
}
