// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenType("HTTPModel")]
    internal partial class HTTPModel { }

    internal static class Usage
    {
        internal static string Read(HTTPModel value) => value.IoStream;
        internal static string ReadAddress(HTTPModel value) => value.IPAddress;
    }
}
