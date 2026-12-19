// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#pragma warning disable SCME0002
namespace Sample
{
    public static class Consumer
    {
        public static AuditClient Create() => new AuditClient(new AuditClientSettings
        {
            Endpoint = new System.Uri("https://example.test"),
            Credential = new System.ClientModel.Primitives.CredentialSettings(null) { CredentialSource = "ApiKey", Key = "not-a-secret" },
            Ipv4 = "first",
            IpV4 = "second"
        });
    }
}
