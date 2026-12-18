// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        [WirePath("settings.items")]
        public IList<string> LegacyValues => Settings?.Items;
    }
}
