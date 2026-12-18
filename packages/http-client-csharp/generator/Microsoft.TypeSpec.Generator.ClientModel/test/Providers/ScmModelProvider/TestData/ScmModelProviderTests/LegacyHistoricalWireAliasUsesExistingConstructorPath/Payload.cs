// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }
    public partial class Payload
    {
        [WirePath("settings.value")]
        public string LegacyValue
        {
            get => Value;
            set => Value = value;
        }
    }
}
