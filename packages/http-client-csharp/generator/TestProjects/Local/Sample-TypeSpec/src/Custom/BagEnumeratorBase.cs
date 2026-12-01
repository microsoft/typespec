// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace SampleTypeSpec
{
    public class BagEnumeratorBase : IEnumerator<KeyValuePair<string, BinaryData>>
    {
        private readonly IEnumerator<KeyValuePair<string, BinaryData>> _inner;

        public BagEnumeratorBase(IDictionary<string, BinaryData> values) =>
            _inner = values.Where(pair => pair.Key != "hidden").GetEnumerator();

        public KeyValuePair<string, BinaryData> Current => _inner.Current;

        object IEnumerator.Current => Current;

        public bool MoveNext() => _inner.MoveNext();

        public void Reset() => _inner.Reset();

        public void Dispose() => _inner.Dispose();
    }
}
