// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Sample.Models
{
    public partial class DownloadUrl
    {
        public string DownloadUrlProperty { get; }
        public string SourceIPUrl { get; }
        public DateTimeOffset UrlExpiresOn { get; }
    }

    public partial class IPUrl
    {
    }

    public partial class DownloadUrlContent
    {
    }

    public partial class IPUrlContent
    {
    }
}
