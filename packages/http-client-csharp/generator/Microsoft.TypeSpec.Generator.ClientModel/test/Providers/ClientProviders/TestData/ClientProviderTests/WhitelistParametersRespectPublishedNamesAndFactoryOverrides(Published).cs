// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample
{
    public static class Consumer
    {
        public static AuditClient Create() => new AuditClient(
            endpoint: new System.Uri("https://example.test"),
            account: "account-value",
            sourceIoStream: "payload");

        public static void Send(AuditClient client) => client.Send(sourceIoStream: "payload", options: null);
    }
}
