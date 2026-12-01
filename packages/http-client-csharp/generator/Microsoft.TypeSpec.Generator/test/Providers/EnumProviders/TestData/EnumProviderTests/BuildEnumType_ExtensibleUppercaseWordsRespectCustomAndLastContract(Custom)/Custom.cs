// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSuppress("IPNOT")]
    [CodeGenSuppress("IPNORValue")]
    public readonly partial struct MockInputEnum
    {
        [CodeGenMember("IPAND")]
        public static MockInputEnum CustomAnd { get; } = new MockInputEnum(IPANDValue);
        private const string IPORValue = "custom-or";
    }
}
