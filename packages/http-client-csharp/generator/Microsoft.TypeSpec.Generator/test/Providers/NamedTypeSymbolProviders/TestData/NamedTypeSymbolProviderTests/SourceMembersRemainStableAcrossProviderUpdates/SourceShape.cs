// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Sample
{
    public class SourceShape
    {
        public SourceShape() : this(default(int?)) { }

        internal SourceShape(int? value) { }

        public void Forward(Action<string> sink) => sink("value");

        public int? Value => null;

        public class Nested { }
    }
}
