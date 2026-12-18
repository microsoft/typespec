// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public static class AcronymConsumer
    {
        public static DerivedModel Create() => new DerivedModel(
            sourceIPAddress: "four",
            httpValue: "two",
            jsonModelWriteCore: "five",
            ioStream: "three",
            httpValue1: "one");
    }
}
