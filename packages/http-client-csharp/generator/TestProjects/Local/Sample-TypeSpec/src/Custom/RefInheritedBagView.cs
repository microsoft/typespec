// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections;
using System.Collections.Generic;

namespace SampleTypeSpec
{
    public ref struct RefInheritedBagView : IEnumerable<KeyValuePair<string, BinaryData>>
    {
        private readonly IDictionary<string, BinaryData> _values;

        public RefInheritedBagView(IDictionary<string, BinaryData> values) => _values = values;

        public BagEnumerator GetEnumerator() => new BagEnumerator(_values);

        IEnumerator<KeyValuePair<string, BinaryData>> IEnumerable<KeyValuePair<string, BinaryData>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
