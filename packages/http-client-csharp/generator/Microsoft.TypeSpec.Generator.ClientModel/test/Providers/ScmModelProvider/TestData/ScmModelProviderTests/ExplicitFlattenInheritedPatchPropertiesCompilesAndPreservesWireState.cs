// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class InheritedPatchRuntime
    {
        public static void Run()
        {
            var patch = new ResourcePatch();
            patch.DisplayName = "kept";
            patch.InnerValue = "nested";
            patch.InnerFlag = true;
            patch.UpdateOnlyValue = "own";
            var model = (IPersistableModel<ResourcePatch>)patch;
            var wire = model.Write(new ModelReaderWriterOptions("J"));
            var copy = model.Create(wire, new ModelReaderWriterOptions("J"));
            if (copy.DisplayName != "kept" || copy.InnerValue != "nested" || copy.InnerFlag != true || copy.UpdateOnlyValue != "own")
            {
                throw new InvalidOperationException("Inherited patch wire values were lost.");
            }
            copy.DisplayName = null;
            if (copy.InnerValue != "nested" || copy.UpdateOnlyValue != "own")
            {
                throw new InvalidOperationException("Clearing a leaf lost sibling storage.");
            }
        }
    }
}
