// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public ref struct CustomBagView : IEnumerable<KeyValuePair<string, BinaryData>>
    {
        [Experimental("SKIP001")]
        public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();
        IEnumerator<KeyValuePair<string, BinaryData>> IEnumerable<KeyValuePair<string, BinaryData>>.GetEnumerator() =>
            Enumerable.Empty<KeyValuePair<string, BinaryData>>().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => Enumerable.Empty<KeyValuePair<string, BinaryData>>().GetEnumerator();
    }

    public partial class TestModel
    {
        [CodeGenMember("AdditionalProperties")]
        public CustomBagView CustomProperties => new CustomBagView();
    }
}
