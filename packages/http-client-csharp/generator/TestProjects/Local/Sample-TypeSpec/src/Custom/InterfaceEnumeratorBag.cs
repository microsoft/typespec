// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    public partial class InterfaceEnumeratorBag
    {
        [CodeGenMember("AdditionalProperties")]
        public RefInterfaceBagView CustomProperties => new RefInterfaceBagView(_additionalBinaryDataProperties);
    }
}
