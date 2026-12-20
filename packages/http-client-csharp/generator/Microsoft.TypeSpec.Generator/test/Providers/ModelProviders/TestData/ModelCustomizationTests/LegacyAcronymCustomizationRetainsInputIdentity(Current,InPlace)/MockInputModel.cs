// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class MockInputModel
    {
        [CodeGenMember("PublicIPHTTPAddress")]
        public BinaryData PublicIPHTTPAddress { get; set; }
    }
}
