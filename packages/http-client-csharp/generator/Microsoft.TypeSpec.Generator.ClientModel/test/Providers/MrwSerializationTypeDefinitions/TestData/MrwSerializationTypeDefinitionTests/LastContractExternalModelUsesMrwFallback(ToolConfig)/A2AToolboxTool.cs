// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Test.External.Models;

namespace Sample.Models
{
    public partial class A2AToolboxTool
    {
        public ToolConfig ToolConfig { get; set; }
        public IDictionary<string, ToolConfig> ToolConfigs { get; }
    }
}
