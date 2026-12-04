// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPAND IPOR IPNOT IPNOR

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSuppress("IPNOT")]
    [CodeGenSuppress("IPNORValue")]
    public readonly partial struct MockInputEnum
    {
        [CodeGenMember("IPAND")]
        public static MockInputEnum CustomAnd { get; } = new MockInputEnum(IPANDValue);
        [CodeGenMember("FooOR")]
        public static MockInputEnum CustomFoo { get; } = new MockInputEnum(FooORValue);
        private const string IPORValue = "custom-or";
    }
}
