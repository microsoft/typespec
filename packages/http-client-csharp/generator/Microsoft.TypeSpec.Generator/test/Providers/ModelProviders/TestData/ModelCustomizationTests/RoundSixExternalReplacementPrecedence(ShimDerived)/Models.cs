// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class ExternalPayload
    {
        [CodeGenMember("publicIpHTTPAddress")]
        public string Address { get; set; }
        public string PublicIPHTTPAddress => Address;
    }

    public partial class MockInputModel
    {
        [CodeGenMember("PublicIPHTTPAddress")]
        public string DerivedExtAddr { get; set; }
    }
}
