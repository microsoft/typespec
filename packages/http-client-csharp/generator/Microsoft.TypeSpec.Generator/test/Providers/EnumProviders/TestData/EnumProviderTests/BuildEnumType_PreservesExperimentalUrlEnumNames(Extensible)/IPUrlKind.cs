// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;

namespace Sample.Models
{
    [Experimental("TEST001")]
    public readonly partial struct IPUrlKind
    {
        public static IPUrlKind CallbackUrl { get; }
        public static IPUrlKind RemovedMember { get; }
    }
}
