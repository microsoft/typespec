// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPIO

namespace Sample
{
    internal static class PublishedEnumConsumer
    {
        internal static IPIOStream Value => IPIOStream.PublishedValue;
        internal static System.Type NewClientType => typeof(IPIoStream);
    }
}
