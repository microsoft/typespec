// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;

namespace Sample.Models
{
    public partial class PublicSiblingDetails
    {
        public string Sibling { get; set; }
    }

    public partial class InternalSiblingDetails
    {
        internal string Sibling { get; set; }
    }

    public partial class PrivateSiblingDetails
    {
        private string Sibling { get; set; }
    }

    public partial class StaticHelperDetails
    {
        public static string Helper { get; set; }
    }

    public partial class InternalStaticHelperDetails
    {
        internal static string Helper { get; set; }
    }

    public partial class PrivateStaticHelperDetails
    {
        private static string Helper { get; set; }
    }

    public partial class ObsoleteHelperDetails
    {
        [Obsolete("Retained compatibility helper")]
        public string Helper { get; set; }
    }

    public partial class PatchHelperDetails
    {
#pragma warning disable SCME0001
        public JsonPatch Helper { get; }
#pragma warning restore SCME0001
    }

    public partial class InternalCandidateDetails
    {
        internal string Name { get; set; }
    }

    public partial class PrivateCandidateDetails
    {
        private string Name { get; set; }
    }

    public partial class WireCandidateDetails
    {
        public string Name { get; set; }
    }

    public partial class NonWireCandidateDetails
    {
        // A field replacement removes the generated property from the canonical
        // property set. The sole remaining property is public but not wire-backed.
        private string Name;
        public string Value { get; set; }
    }
}
