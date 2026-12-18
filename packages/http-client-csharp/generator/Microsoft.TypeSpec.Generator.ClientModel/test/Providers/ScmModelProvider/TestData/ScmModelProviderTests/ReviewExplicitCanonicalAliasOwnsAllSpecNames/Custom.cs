// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class Payload
    {
        [CodeGenMember("Foo")]
        public string Renamed { get; set; }
        public string foo { get; set; }
    }

    public partial class CollisionPayload
    {
        [CodeGenMember("CollisionPayload")]
        public string Renamed { get; set; }
        public string CollisionPayloadProperty { get; set; }
    }
}
