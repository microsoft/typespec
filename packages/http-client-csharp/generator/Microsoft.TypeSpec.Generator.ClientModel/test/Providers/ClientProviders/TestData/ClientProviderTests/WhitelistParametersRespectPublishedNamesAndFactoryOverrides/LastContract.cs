// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel;
using System.ClientModel.Primitives;

namespace Sample
{
    public class AuditClientOptions : ClientPipelineOptions
    {
    }

    public partial class AuditClient
    {
        public AuditClient(Uri endpoint, string account, string sourceIoStream, AuditClientOptions options = null)
        {
        }

        public virtual ClientResult Send(string sourceIoStream, RequestOptions options = null) => default;
    }
}
