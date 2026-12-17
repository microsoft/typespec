// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public enum Keys
    {
        [CodeGenMember("PublicIPHTTPKey")]
        CustomKey = 42
    }
}
