// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class HttpDates
    {
        [CodeGenMember("HTTPStartOn")]
        public DateTimeOffset? HTTPStartOn { get; set; }
    }

    public partial class SasDates
    {
        [CodeGenMember("SASExpirationOn")]
        public DateTimeOffset? SASExpirationOn { get; set; }
    }
}
