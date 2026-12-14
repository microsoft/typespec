// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class ForwardingPatchRuntime
    {
        public static void Run()
        {
            var patch = new ForwardingPatch { DisplayName = "kept", Id = "independent-id" };
            string received = null;
            patch.Forward(value => received = value);
            if (received != "kept")
            {
                throw new InvalidOperationException("Non-wire helper was lost.");
            }
            patch.Name(value => received = value);
            if (received != "independent-id")
            {
                throw new InvalidOperationException("Conflicting helper was lost.");
            }
        }
    }
}
