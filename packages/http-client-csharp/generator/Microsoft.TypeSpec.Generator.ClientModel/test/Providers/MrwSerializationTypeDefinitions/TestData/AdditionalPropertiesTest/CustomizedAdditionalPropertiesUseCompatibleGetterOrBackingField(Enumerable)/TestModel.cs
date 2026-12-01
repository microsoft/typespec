// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class TestModel
    {
        [CodeGenMember("AdditionalProperties")]
        public IEnumerable<KeyValuePair<string, BinaryData>> CustomProperties => _additionalBinaryDataProperties;
    }
}
