// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;

namespace SampleTypeSpec
{
    public ref struct RefPatternBagView
    {
        private readonly IDictionary<string, BinaryData> _values;

        public RefPatternBagView(IDictionary<string, BinaryData> values) => _values = values;

        public Dictionary<string, BinaryData>.Enumerator GetEnumerator() =>
            _values.Where(pair => pair.Key != "hidden").ToDictionary(pair => pair.Key, pair => pair.Value).GetEnumerator();
    }
}
