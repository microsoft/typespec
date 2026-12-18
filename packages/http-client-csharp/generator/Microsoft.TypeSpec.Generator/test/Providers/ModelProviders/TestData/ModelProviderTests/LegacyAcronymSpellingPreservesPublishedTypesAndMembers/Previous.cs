// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP IPECDH

namespace Sample.Models
{
    public partial class PublicIPHTTPAddress
    {
        public string PublicIPHTTPValue { get; set; }
        public string PublicIPECDHValue { get; set; }
    }

    public partial class PublicIPECDHKey
    {
        public string PublicIPHTTPValue { get; set; }
        public string PublicIPECDHValue { get; set; }
    }

    public partial class PublicIPHTTPContent
    {
        public string PublicIPHTTPValue { get; set; }
        public string PublicIPECDHValue { get; set; }
    }
}
