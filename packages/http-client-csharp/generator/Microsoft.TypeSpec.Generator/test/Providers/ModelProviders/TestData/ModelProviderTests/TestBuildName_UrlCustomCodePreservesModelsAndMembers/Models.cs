// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class DownloadUrl
    {
        [CodeGenMember("SourceUrlOverride")]
        public string CustomSource { get; set; }

        [CodeGenMember("SourceIPUrl")]
        public string CustomIPSource { get; set; }
    }

    public partial class IPUrl
    {
    }

    public partial class DownloadUrlContent
    {
    }
}
