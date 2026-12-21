// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class ExternalPayload
    {
        [CodeGenMember("rawFoo")]
        public string FooProperty { get; set; }
    }

    public partial class Foo
    {
        [CodeGenMember("FooProperty")]
        public string DerivedExtFoo { get; set; }
    }
}
