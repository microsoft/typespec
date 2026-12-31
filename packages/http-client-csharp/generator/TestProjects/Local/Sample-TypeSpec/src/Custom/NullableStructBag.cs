// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

#pragma warning disable VIEW001
namespace SampleTypeSpec
{
    public partial class NullableStructBag
    {
        [CodeGenMember("AdditionalProperties")]
        public BagValueView? CustomProperties => _additionalBinaryDataProperties == null || _additionalBinaryDataProperties.ContainsKey("fallback")
            ? null : new BagValueView(_additionalBinaryDataProperties);

        public static NullableStructBag CreateWithNullBag() => new NullableStructBag("model", null);
    }
}
#pragma warning restore VIEW001
