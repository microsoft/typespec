// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class RefStructBag
    {
        [CodeGenMember("AdditionalProperties")]
        public RefBagView CustomProperties => new RefBagView(_additionalBinaryDataProperties);
    }
}
