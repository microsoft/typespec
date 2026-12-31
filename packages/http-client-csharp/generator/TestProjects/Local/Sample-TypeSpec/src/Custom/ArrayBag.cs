// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class ArrayBag
    {
        [CodeGenMember("AdditionalProperties")]
        public KeyValuePair<string, BinaryData>[] CustomProperties =>
            _additionalBinaryDataProperties.Where(pair => pair.Key != "hidden").ToArray();
    }
}
