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

    public static class StaticOwnerFlattenRuntime
    {
        public static void Run()
        {
            var constructed = new ParentModel("constructor");
            var factory = SampleModelFactory.ParentModel("factory");
            var defaults = SampleModelFactory.ParentModel();
            Assert.AreEqual("constructor", constructed.WrapperValueLeaf);
            Assert.AreEqual("factory", factory.WrapperValueLeaf);
            Assert.IsNull(defaults.WrapperValueLeaf);
            var options = new ModelReaderWriterOptions("W");
            foreach (var model in new[] { constructed, factory, defaults })
            {
                model.WrapperValueLeaf = "updated";
                Assert.AreEqual("updated", model.WrapperValueLeaf);
                var json = ((IPersistableModel<ParentModel>)model).Write(options);
                using var document = JsonDocument.Parse(json);
                Assert.AreEqual(1, document.RootElement.EnumerateObject().Count());
                Assert.AreEqual("updated", document.RootElement.GetProperty("wrapper").GetProperty("value").GetProperty("leaf").GetString());
                var restored = ((IPersistableModel<ParentModel>)defaults).Create(json, options);
                Assert.AreEqual("updated", restored.WrapperValueLeaf);
            }
            foreach (var json in new[] { "{}", "{\"wrapper\":null}", "{\"wrapper\":{}}", "{\"wrapper\":{\"value\":null}}" })
            {
                var missing = ((IPersistableModel<ParentModel>)defaults).Create(BinaryData.FromString(json), options);
                Assert.IsNull(missing.WrapperValueLeaf);
                missing.WrapperValueLeaf = "recovered";
                var restored = ((IPersistableModel<ParentModel>)defaults).Create(((IPersistableModel<ParentModel>)missing).Write(options), options);
                Assert.AreEqual("recovered", restored.WrapperValueLeaf);
            }
        }
    }
}
