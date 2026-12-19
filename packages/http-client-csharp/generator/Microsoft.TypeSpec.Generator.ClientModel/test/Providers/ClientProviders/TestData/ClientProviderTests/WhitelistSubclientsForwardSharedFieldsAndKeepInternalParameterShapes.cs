// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample
{
    public static class Consumer
    {
        public static ChildClient Create()
        {
            var client = new ParentClient(
                endpoint: new System.Uri("https://example.test"),
                sourceIPAddress: "shared");
            return client.GetChildClient(requiredValue: "required", optionalValue: "optional");
        }
    }
}
