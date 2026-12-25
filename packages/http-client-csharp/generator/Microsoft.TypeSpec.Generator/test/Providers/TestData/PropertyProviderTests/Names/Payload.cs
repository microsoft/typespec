// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP IPXYZ

namespace Sample.Models
{
    public partial class Payload
    {
        public string PublicIPHTTPAddress { get; set; }
        public System.DateTimeOffset? SASExpirationOn { get; set; }
        public System.DateTimeOffset? HTTPStartOn { get; set; }
        public System.DateTimeOffset? VMCreationOn { get; set; }
        public System.DateTimeOffset? IDDeletionOn { get; set; }
        public System.DateTimeOffset? PublicIPHTTPStartOn { get; set; }
        public System.DateTimeOffset? IPXYZStartOn { get; set; }
    }
}
