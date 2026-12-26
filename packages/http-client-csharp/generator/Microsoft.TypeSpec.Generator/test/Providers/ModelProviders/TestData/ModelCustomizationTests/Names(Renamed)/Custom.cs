// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class MockInputModel
    {
        [CodeGenMember("PublicIPHTTPAddress")]
        public string Address { get; set; }
    }

    public partial class InPlaceModel
    {
        [CodeGenMember("PublicIPHTTPAddress")]
        public BinaryData PublicIPHTTPAddress { get; set; }
    }

    public partial class HandwrittenModel
    {
        public BinaryData PublicIPHTTPAddress { get; set; }
    }
}
