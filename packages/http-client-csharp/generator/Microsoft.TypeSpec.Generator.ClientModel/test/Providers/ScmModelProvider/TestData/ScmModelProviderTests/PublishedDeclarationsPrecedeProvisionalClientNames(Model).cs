// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPIO

namespace Sample
{
    internal static class PublishedModelConsumer
    {
        internal static string Read(IPIOStream value) => value.PublishedValue;
        internal static System.Type NewClientType => typeof(IPIoStream);
    }
}
