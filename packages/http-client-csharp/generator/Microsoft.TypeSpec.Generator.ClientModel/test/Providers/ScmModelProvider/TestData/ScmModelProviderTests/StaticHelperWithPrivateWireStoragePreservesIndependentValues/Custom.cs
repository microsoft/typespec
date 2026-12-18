// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class Details
    {
        public static string Helper => "infrastructure";

        [CodeGenMember("helper")]
        internal string WireHelper { get; set; }
    }
}
