// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class ToolboxPolicies
    {
        public ContentFilterConfiguration ContentFilterConfiguration { get; set; }
    }

    public partial class ContentFilterConfiguration
    {
        public string Name { get; }
    }
}
