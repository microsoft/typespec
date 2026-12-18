// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPECDH

namespace Sample.Models
{
    public readonly partial struct LegacyValues
    {
        private const string PublicIPECDHKeyValue = "wire";
        public static LegacyValues PublicIPECDHKey { get; } = new LegacyValues(PublicIPECDHKeyValue);
        public LegacyValues(string value) { }
    }
}
