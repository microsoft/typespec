// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace SampleTypeSpec
{
    public interface ICompatibleBagEnumerator : IEnumerator<KeyValuePair<string, BinaryData>>
    {
    }
}
