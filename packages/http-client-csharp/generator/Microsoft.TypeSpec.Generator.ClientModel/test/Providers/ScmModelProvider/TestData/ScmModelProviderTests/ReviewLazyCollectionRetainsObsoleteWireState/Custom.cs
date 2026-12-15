// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class Payload
    {
        [CodeGenMember("details")]
        public Details Details { get; set; }
    }

    public partial class NestedPayload
    {
        [CodeGenMember("middle")]
        public Middle Middle { get; set; }
    }

    public partial class Details
    {
        [Obsolete("Retained historical wire state.")]
        public string Legacy { get; set; }
    }
}
