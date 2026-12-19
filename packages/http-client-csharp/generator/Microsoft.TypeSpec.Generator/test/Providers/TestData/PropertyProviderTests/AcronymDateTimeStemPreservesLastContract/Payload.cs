// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Sample.Models
{
    public partial class Payload
    {
        public DateTimeOffset? SASExpirationOn { get; set; }
        public DateTimeOffset HTTPStartOn { get; set; }
        public DateTimeOffset VMCreationOn { get; set; }
        public DateTimeOffset IDDeletionOn { get; set; }
        public DateTimeOffset PublicIPHTTPStartOn { get; set; }
        public DateTimeOffset IPXYZStartOn { get; set; }
    }
}
