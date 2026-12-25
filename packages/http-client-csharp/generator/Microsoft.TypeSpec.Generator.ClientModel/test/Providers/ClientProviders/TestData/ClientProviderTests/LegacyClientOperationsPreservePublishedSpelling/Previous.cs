// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP IPECDH

using System.ClientModel;
using System.ClientModel.Primitives;
using System.Threading;
using System.Threading.Tasks;

namespace Sample
{
    public partial class PublicIPHTTPClient
    {
        public virtual ClientResult GetPublicIPHTTPKey(string sourceIPHTTPKey, RequestOptions options = null) => default;
        public virtual Task<ClientResult> GetPublicIPHTTPKeyAsync(string sourceIPHTTPKey, RequestOptions options = null) => default;
        public virtual ClientResult GetPublicIPHTTPKey(string sourceIPHTTPKey, CancellationToken cancellationToken = default) => default;
        public virtual Task<ClientResult> GetPublicIPHTTPKeyAsync(string sourceIPHTTPKey, CancellationToken cancellationToken = default) => default;
    }

    public partial class PublicIPECDHClient
    {
        public virtual ClientResult GetPublicIPECDHKey(string sourceIPECDHKey, RequestOptions options = null) => default;
        public virtual Task<ClientResult> GetPublicIPECDHKeyAsync(string sourceIPECDHKey, RequestOptions options = null) => default;
        public virtual ClientResult GetPublicIPECDHKey(string sourceIPECDHKey, CancellationToken cancellationToken = default) => default;
        public virtual Task<ClientResult> GetPublicIPECDHKeyAsync(string sourceIPECDHKey, CancellationToken cancellationToken = default) => default;
    }
}
