// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class NullableStructBag
    {
        [CodeGenMember("AdditionalProperties")]
        public BagValueView? CustomProperties => _additionalBinaryDataProperties.ContainsKey("fallback")
            ? null : new BagValueView(_additionalBinaryDataProperties);
    }
}
