// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSerialization(nameof(Items), "customItems")]
    public partial class Payload
    {
        [CodeGenMember("items")]
        public string RenamedItems { get; set; }

        public Item Items { get; set; }
    }
}
