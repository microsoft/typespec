// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPECDH

using System;
using System.ClientModel.Primitives;

namespace Sample
{
    public partial class TestClient
    {
        public TestClient(Uri endpoint, string account, string sourceIoStream) { }
        public TestClient(Uri endpoint, string account, string sourceIoStream, TestClientOptions options) { }
    }

    public partial class AlgorithmClient
    {
        public AlgorithmClient(Uri endpoint, string account, string sourceIPECDHKey) { }
        public AlgorithmClient(Uri endpoint, string account, string sourceIPECDHKey, AlgorithmClientOptions options) { }
    }

    public partial class TestClientOptions : ClientPipelineOptions { }
    public partial class AlgorithmClientOptions : ClientPipelineOptions { }
}
