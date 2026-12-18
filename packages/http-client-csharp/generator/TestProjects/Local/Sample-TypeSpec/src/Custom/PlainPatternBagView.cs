// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace SampleTypeSpec
{
    public readonly struct PlainPatternBagView
    {
        private readonly IDictionary<string, BinaryData> _values;

        public PlainPatternBagView(IDictionary<string, BinaryData> values) => _values = values;

        [Experimental("ENUM001")]
        public Dictionary<string, BinaryData>.Enumerator GetEnumerator() =>
            _values.Where(pair => pair.Key != "hidden").ToDictionary(pair => pair.Key, pair => pair.Value).GetEnumerator();
    }
}
