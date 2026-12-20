// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenType("HTTPStartOn")]
    public partial class HttpStartOn
    {
        [CodeGenMember("Other")]
        public string HttpStartOnProperty { get; set; }
    }
}
