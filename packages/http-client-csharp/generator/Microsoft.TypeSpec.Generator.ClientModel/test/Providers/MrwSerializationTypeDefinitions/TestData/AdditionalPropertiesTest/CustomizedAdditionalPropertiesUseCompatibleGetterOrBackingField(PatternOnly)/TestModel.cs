// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public ref struct CustomBagView
    {
        private readonly IDictionary<string, BinaryData> _values;
        public CustomBagView(IDictionary<string, BinaryData> values) => _values = values;
        public Dictionary<string, BinaryData>.Enumerator GetEnumerator() =>
            _values.Where(pair => pair.Key != "hidden").ToDictionary(pair => pair.Key, pair => pair.Value).GetEnumerator();
    }

    public partial class TestModel
    {
        [CodeGenMember("AdditionalProperties")]
        public CustomBagView CustomProperties => new CustomBagView(_additionalBinaryDataProperties);
    }
}
