// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class TestModel
    {
        [CodeGenMember("AdditionalProperties")]
        public IDictionary<string, string> CustomProperties => new Dictionary<string, string>();
    }
}
