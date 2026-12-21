// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class ExternalPayload
    {
        [CodeGenMember("rawAddr")]
        public string PublicIPHttpAddress { get; set; }
    }

    public partial class MockInputModel
    {
        [CodeGenMember("PublicIPHttpAddress")]
        public string DerivedExtAddr { get; set; }
    }
}
