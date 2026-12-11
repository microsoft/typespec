// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class WrappedBag
    {
        [CodeGenMember("AdditionalProperties")]
        public CustomBagView CustomProperties => new CustomBagView(_additionalBinaryDataProperties);
    }
}
