// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Reflection;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class LegacyReferenceNullRuntime
    {
        public static void Run()
        {
            var model = new ZooData();
            var storage = typeof(ZooData).GetProperty("Properties", BindingFlags.Instance | BindingFlags.NonPublic)!;
            if (storage.GetValue(model) != null)
            {
                throw new Exception("Construction must leave the optional wrapper absent.");
            }
            model.Name = null;
            if (storage.GetValue(model) == null)
            {
                throw new Exception("The legacy reference setter materializes missing storage even for null.");
            }
            model.Count = 42;
            model.Name = "before";
            var existing = storage.GetValue(model);
            model.Name = null;
            if (model.Name != null)
            {
                throw new Exception("Null must be assigned to the reference leaf, not ignored.");
            }
            if (!ReferenceEquals(existing, storage.GetValue(model)) || model.Count != 42)
            {
                throw new Exception("Assigning null must retain the wrapper and independent sibling values.");
            }
            model.Count = null;
            if (model.Count != 42)
            {
                throw new Exception("Lifted nonnullable value-type null remains a no-op.");
            }
        }
    }
}
