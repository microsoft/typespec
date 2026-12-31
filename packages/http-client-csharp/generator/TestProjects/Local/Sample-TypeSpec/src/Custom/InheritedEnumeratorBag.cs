// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class InheritedEnumeratorBag
    {
        [CodeGenMember("AdditionalProperties")]
        public RefInheritedBagView CustomProperties => new RefInheritedBagView(_additionalBinaryDataProperties);
    }
}
