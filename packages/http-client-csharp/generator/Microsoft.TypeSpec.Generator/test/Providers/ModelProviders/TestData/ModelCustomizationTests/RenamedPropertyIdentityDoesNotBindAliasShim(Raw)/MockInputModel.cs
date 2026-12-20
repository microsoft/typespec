// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class MockInputModel
    {
        [CodeGenMember("publicIpHTTPAddress")]
        public string Address { get; set; }
        [Obsolete]
        public string PublicIPHTTPAddress => Address;
    }
}
