// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP

using System;

namespace Sample.Models
{
    public partial class MockInputModel
    {
        public string Address { get; set; }
    }

    public partial class InPlaceModel
    {
        public BinaryData PublicIPHTTPAddress { get; set; }
    }

    public partial class HandwrittenModel
    {
        public BinaryData PublicIPHTTPAddress { get; set; }
    }

    public partial class HttpDates
    {
        public DateTimeOffset? HTTPStartOn { get; set; }
    }

    public partial class SasDates
    {
        public DateTimeOffset? SASExpirationOn { get; set; }
    }
}
