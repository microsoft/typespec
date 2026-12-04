// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#nullable disable
using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class ObliviousBag
    {
        [CodeGenMember("AdditionalProperties")]
        public IDictionary<string, BinaryData> CustomProperties => null;
    }
}
