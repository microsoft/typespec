// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using Microsoft.TypeSpec.Generator.Customizations;
namespace Sample.Models
{
    public partial class Payload
    {
        [CodeGenMember("details")]
        public Details Details { get; set; }
    }
    public partial class RenamedOwner
    {
        [CodeGenMember("details")]
        public Details WireDetails { get; set; }
    }
}
