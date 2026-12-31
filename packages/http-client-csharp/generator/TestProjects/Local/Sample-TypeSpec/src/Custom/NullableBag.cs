// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class NullableBag
    {
        [CodeGenMember("AdditionalProperties")]
        public IReadOnlyDictionary<string, BinaryData>? CustomProperties => null;
    }
}
