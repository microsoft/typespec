// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class ObsoleteLazyCollectionRuntime
    {
        public static void Run(bool nested, string alias)
        {
            if (nested)
            {
                Verify(new NestedPayload(), true, alias);
            }
            else
            {
                Verify(new Payload(), false, alias);
            }
        }

        private static void Verify<T>(T value, bool nested, string alias) where T : IPersistableModel<T>
        {
            if (!string.IsNullOrEmpty(alias))
            {
                typeof(T).GetProperty(alias)?.GetValue(value);
            }
            Assert.AreEqual("{}", value.Write(new ModelReaderWriterOptions("W")).ToString());
            var wrapper = typeof(T).GetProperty(nested ? "Middle" : "Details");
            var storage = wrapper.GetValue(value);
            if (storage == null)
            {
                storage = Activator.CreateInstance(wrapper.PropertyType);
                wrapper.SetValue(value, storage);
            }
            var details = nested ? (Details)storage.GetType().GetProperty("Details",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).GetValue(storage) : (Details)storage;
#pragma warning disable CS0618
            details.Legacy = "kept";
#pragma warning restore CS0618
            Assert.AreEqual(nested ? "{\"middle\":{\"details\":{\"legacy\":\"kept\"}}}" : "{\"details\":{\"legacy\":\"kept\"}}",
                value.Write(new ModelReaderWriterOptions("W")).ToString());
        }
    }
}
