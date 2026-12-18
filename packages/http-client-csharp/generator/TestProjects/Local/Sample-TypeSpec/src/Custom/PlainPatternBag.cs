// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class PlainPatternBag
    {
        [CodeGenMember("AdditionalProperties")]
        public PlainPatternBagView CustomProperties => new PlainPatternBagView(_additionalBinaryDataProperties);
    }
}
