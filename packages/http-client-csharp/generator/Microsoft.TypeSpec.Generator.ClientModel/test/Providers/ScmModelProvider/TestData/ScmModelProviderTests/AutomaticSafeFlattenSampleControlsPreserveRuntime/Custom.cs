// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class StaticHelperDetails
    {
        public static int Helper => 17;
    }

    public partial class InternalSiblingDetails
    {
        internal int Sibling { get; set; }
    }

    public partial class PrivateSiblingDetails
    {
        private int Sibling { get; set; }
    }
}
