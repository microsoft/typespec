// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSuppress("OptionalPayload", typeof(string), typeof(string), typeof(IDictionary<string, BinaryData>))]
    public partial class OptionalPayload
    {
        internal OptionalPayload(string name, string description = default, IDictionary<string, BinaryData> additionalBinaryDataProperties = default)
        {
            Name = name;
            Description = description;
            _additionalBinaryDataProperties = additionalBinaryDataProperties;
        }

        internal OptionalPayload(string name, Uri description = default, IDictionary<string, BinaryData> additionalBinaryDataProperties = default)
        {
            Name = name;
            Description = description?.ToString();
            _additionalBinaryDataProperties = additionalBinaryDataProperties;
        }
    }
}
