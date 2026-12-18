// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class TestModel
    {
        [CodeGenMember("AdditionalProperties")]
        [Experimental("BAG001")]
        public IDictionary<string, BinaryData> CustomProperties => _additionalBinaryDataProperties;
    }
}
