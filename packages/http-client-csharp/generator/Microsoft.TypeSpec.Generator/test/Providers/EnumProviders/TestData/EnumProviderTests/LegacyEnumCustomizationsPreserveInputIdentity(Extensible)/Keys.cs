// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public readonly partial struct Keys
    {
        [CodeGenMember("PublicIPHTTPKey")]
        public static Keys CustomKey { get; } = new Keys(PublicIPHTTPKeyValue);
    }
}
