// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    public partial class AuditClientSettings
    {
        [CodeGenMember("IPAddress")]
        public string CustomAddress { get; set; }
    }
}
