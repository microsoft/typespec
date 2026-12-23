// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace SampleTypeSpec
{
    public ref struct RefBagView : IEnumerable<KeyValuePair<string, BinaryData>>
    {
        private readonly IDictionary<string, BinaryData> _values;

        public RefBagView(IDictionary<string, BinaryData> values) => _values = values;

        public Dictionary<string, BinaryData>.Enumerator GetEnumerator() =>
            _values.Where(pair => pair.Key != "hidden").ToDictionary(pair => pair.Key, pair => pair.Value).GetEnumerator();

        IEnumerator<KeyValuePair<string, BinaryData>> IEnumerable<KeyValuePair<string, BinaryData>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
