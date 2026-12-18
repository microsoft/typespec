// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class Details
    {
        // An independent public member without wire information must not be lost
        // merely because the input model has only one property.
        public string CustomValue { get; set; }
    }
}
