// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public struct BagEnumerator
    {
        [Experimental("CURRENT001")]
        public KeyValuePair<string, BinaryData> Current => default;
        [Experimental("MOVE001")]
        public bool MoveNext() => false;
        [Experimental("UNUSED001")]
        public bool MoveNext(int count) => false;
    }

    public ref struct BagView
    {
        [Experimental("ENUM001")]
        public BagEnumerator GetEnumerator() => default;
    }

    public partial class TestModel
    {
        [CodeGenMember("AdditionalProperties")]
        public BagView CustomProperties => default;
    }
}
