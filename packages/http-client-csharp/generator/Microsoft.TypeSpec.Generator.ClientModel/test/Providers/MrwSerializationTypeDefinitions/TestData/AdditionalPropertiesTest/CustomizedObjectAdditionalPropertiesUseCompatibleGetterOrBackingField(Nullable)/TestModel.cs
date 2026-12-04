// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#nullable enable
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class TestModel
    {
        [CodeGenMember("AdditionalProperties")]
        public IEnumerable<KeyValuePair<string, object?>> CustomProperties =>
            _additionalBinaryDataProperties.Where(pair => pair.Key != "hidden");
    }
}
