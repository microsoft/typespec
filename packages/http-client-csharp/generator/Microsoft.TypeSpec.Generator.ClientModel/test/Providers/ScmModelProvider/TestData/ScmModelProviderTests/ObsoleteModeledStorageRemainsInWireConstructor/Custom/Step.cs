// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Sample.Models
{
    public partial class Step
    {
        [Obsolete("Use Size instead.")]
        public long OldPropertyName { get; set; }
    }
}
