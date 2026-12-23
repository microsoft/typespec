// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleTypeSpec
{
    internal partial class MappedElsewhereBag
    {
        [CodeGenMember("Other")]
        public string AdditionalProperties { get; set; }

        public static MappedElsewhereBag CreateWithNullBag() => new MappedElsewhereBag("model", null);
    }
}
