// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample
{
    internal static class ParameterFallbackConsumer
    {
        internal static void Send(TestClient client) => client.Send(
            __STREAM__: "stream-value",
            sourceIPHttpKey: "canonical-value",
            sourceIpHTTPKey: "tenant-value",
            __LEGACY__: "legacy-value",
            __NUMBERED__: "numbered-value");
    }
}
