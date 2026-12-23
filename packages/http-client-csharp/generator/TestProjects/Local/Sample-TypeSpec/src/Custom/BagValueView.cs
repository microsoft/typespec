// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace SampleTypeSpec
{
    [Experimental("VIEW001")]
    public readonly struct BagValueView : IEnumerable<KeyValuePair<string, BinaryData>>
    {
        private readonly IDictionary<string, BinaryData> _values;

        public BagValueView(IDictionary<string, BinaryData> values) => _values = values;

        public IEnumerator<KeyValuePair<string, BinaryData>> GetEnumerator() =>
            _values.Where(pair => pair.Key != "hidden").GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
