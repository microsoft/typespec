// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class TestModel
    {
        public string AdditionalProperties { get; set; }
        [CodeGenMember("AdditionalProperties")]
        public IDictionary<string, BinaryData> CustomProperties => _additionalBinaryDataProperties;
    }
}
