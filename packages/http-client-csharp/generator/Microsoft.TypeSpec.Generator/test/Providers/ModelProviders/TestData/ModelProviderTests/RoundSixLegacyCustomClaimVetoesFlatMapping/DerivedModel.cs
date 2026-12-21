// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class DerivedModel
    {
        [CodeGenMember("PublicIPHTTPAddress")]
        public string Address { get; set; }
    }
}
