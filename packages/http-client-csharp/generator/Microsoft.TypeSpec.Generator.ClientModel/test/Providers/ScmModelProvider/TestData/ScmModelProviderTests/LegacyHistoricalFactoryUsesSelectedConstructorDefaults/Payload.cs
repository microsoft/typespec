// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSuppress("Payload", typeof(string), typeof(string), typeof(IDictionary<string, BinaryData>))]
    public partial class Payload
    {
        internal Payload(string name, string description, IDictionary<string, BinaryData> additionalBinaryDataProperties)
        {
            Name = name;
            Description = description;
            _additionalBinaryDataProperties = additionalBinaryDataProperties;
        }

        internal Payload(string name, Uri description, IDictionary<string, BinaryData> additionalBinaryDataProperties)
        {
            Name = name;
            Description = description?.ToString();
            _additionalBinaryDataProperties = additionalBinaryDataProperties;
        }
    }
}
