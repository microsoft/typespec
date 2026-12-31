// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class ConflictBag
    {
        [CodeGenMember("AdditionalProperties")]
        public IDictionary<string, BinaryData> options => _additionalBinaryDataProperties;
    }
}
