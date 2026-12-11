// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace SampleTypeSpec
{
    public class BagEnumeratorBase : IEnumerator<KeyValuePair<string, BinaryData>>
    {
        private readonly IEnumerator<KeyValuePair<string, BinaryData>> _inner;

        public BagEnumeratorBase(IDictionary<string, BinaryData> values) =>
            _inner = values.Where(pair => pair.Key != "hidden").GetEnumerator();

        [Experimental("CURRENT001")]
        public KeyValuePair<string, BinaryData> Current => _inner.Current;

#pragma warning disable CURRENT001
        object IEnumerator.Current => Current;
#pragma warning restore CURRENT001

        [Experimental("MOVE001")]
        public bool MoveNext() => _inner.MoveNext();

        [Experimental("UNUSED001")]
        public bool MoveNext(int count) => count > 0 && _inner.MoveNext();

        public void Reset() => _inner.Reset();

        public void Dispose() => _inner.Dispose();
    }
}
