// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class Payload
    {
        [CodeGenMember("items")]
        public IList<Item> FirstItems { get; set; }

        [CodeGenMember("items")]
        public string LastItems { get; set; }
    }
}
