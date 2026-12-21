// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.TypeSpec.Generator.Tests.Providers.ModelProviders
{
    public class LegacyAcronymFrameworkBase
    {
        public LegacyAcronymFrameworkBase(string resourceID = "", string httpMethod = "", string publicIPHTTPAddress = "")
        {
            ResourceID = resourceID;
            HTTPMethod = httpMethod;
            PublicIPHTTPAddress = publicIPHTTPAddress;
        }

        public string ResourceID { get; set; }
        public string HTTPMethod { get; set; }
        public string PublicIPHTTPAddress { get; set; }
    }
}
