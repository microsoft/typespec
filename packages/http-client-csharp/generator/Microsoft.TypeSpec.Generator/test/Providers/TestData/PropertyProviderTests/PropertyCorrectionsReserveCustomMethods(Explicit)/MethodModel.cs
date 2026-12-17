// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public interface IStream
    {
        void IOStream();
    }

    public partial class MethodModel : IStream
    {
        void IStream.IOStream() { }
    }
}
