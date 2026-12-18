// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using Microsoft.TypeSpec.Generator.Customizations;
namespace Sample.Models
{
    public partial class Payload
    {
        [CodeGenMember("foo")]
        public string Renamed { get; set; }
        public string Foo { get; set; }
    }
}
