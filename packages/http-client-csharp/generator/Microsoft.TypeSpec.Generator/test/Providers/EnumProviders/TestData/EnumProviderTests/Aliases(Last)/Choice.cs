// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public readonly partial struct Choice
    {
        public static Choice URI { get; }
        public static Choice InvalidVMFamilyName { get; }
        public static Choice MicrosoftEntraID { get; }
        public static Choice PublicIpHTTPAddress { get; }
    }

    public enum FixedChoice
    {
        URI,
        InvalidVMFamilyName,
        MicrosoftEntraID,
        PublicIpHTTPAddress
    }
}
