// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class NullBackingBag
    {
        public int GetterCalls { get; private set; }

        [CodeGenMember("AdditionalProperties")]
        public IDictionary<string, BinaryData> CustomProperties
        {
            get
            {
                GetterCalls++;
                return _additionalBinaryDataProperties;
            }
        }

        public static NullBackingBag CreateWithNullBag() => new NullBackingBag("model", null);
    }
}
