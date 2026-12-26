// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP

namespace Sample.Models
{
    public readonly partial struct Choice
    {
        public static Choice Uri => URI;
        public static Choice InvalidVmFamilyName => InvalidVMFamilyName;
        public static Choice MicrosoftEntraId => MicrosoftEntraID;
        public static Choice PublicIPHTTPAddress => PublicIpHTTPAddress;
    }

    public enum FixedChoice
    {
        Uri,
        InvalidVmFamilyName,
        MicrosoftEntraId,
        PublicIPHTTPAddress
    }
}
