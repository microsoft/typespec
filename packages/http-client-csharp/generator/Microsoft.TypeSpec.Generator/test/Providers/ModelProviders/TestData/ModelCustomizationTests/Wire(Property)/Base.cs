// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class ExternalPayload
    {
        [CodeGenMember("publicIpHTTPAddress")]
        public string PublicIPHTTPAddress { get; set; }
    }
}
