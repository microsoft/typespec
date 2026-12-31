// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class PatternOnlyBag
    {
        [CodeGenMember("AdditionalProperties")]
        public RefPatternBagView CustomProperties => new RefPatternBagView(_additionalBinaryDataProperties);
    }
}
