// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class ObjectOwner
    {
        [CodeGenMember("details")]
        public object Details { get; set; }
    }

    public partial class StringOwner
    {
        [CodeGenMember("details")]
        public string Details { get; set; }
    }

    public partial class CompatibleOwner
    {
        [CodeGenMember("details")]
        public Details Details { get; set; }
    }
}
