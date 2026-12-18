// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace SampleTypeSpec
{
    public class BagEnumerator : BagEnumeratorBase, ICompatibleBagEnumerator
    {
        public BagEnumerator(IDictionary<string, BinaryData> values) : base(values)
        {
        }
    }
}
