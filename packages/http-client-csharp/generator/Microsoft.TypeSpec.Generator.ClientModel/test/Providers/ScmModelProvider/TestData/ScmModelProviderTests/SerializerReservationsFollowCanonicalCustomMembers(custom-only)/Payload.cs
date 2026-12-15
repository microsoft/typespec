// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSerialization(nameof(CustomItem), "customItem")]
    public partial class Payload
    {
        public Item CustomItem { get; set; }
    }
}
