// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace SampleTypeSpec
{
    public class CustomBagView : IEnumerable<KeyValuePair<string, BinaryData>>
    {
        private readonly IDictionary<string, BinaryData> _values;

        public CustomBagView(IDictionary<string, BinaryData> values) => _values = values;

        // The generator must use the verified interface rather than this public enumerator.
        public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

        IEnumerator<KeyValuePair<string, BinaryData>> IEnumerable<KeyValuePair<string, BinaryData>>.GetEnumerator() =>
            _values.Where(pair => pair.Key != "hidden").GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<KeyValuePair<string, BinaryData>>)this).GetEnumerator();
    }
}
