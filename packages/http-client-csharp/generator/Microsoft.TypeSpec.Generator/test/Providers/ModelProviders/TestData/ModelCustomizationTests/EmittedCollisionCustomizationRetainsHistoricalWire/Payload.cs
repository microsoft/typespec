// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenType("HTTPStartOn")]
    public partial class HttpStartOn
    {
        [CodeGenMember("HttpStartOnProperty")]
        public DateTimeOffset? HttpStartOnProperty { get; set; }
    }
}
