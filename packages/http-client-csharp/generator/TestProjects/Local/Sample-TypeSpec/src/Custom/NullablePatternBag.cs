// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#nullable enable
using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class NullablePatternBag
    {
        public int GetterCalls { get; private set; }

        [CodeGenMember("AdditionalProperties")]
        public NullablePatternBagView? CustomProperties
        {
            get
            {
                GetterCalls++;
                return _additionalBinaryDataProperties == null || _additionalBinaryDataProperties.ContainsKey("fallback")
                    ? null : new NullablePatternBagView(_additionalBinaryDataProperties);
            }
        }

        public static NullablePatternBag CreateWithNullBag() => new NullablePatternBag("model", null);
    }
}
