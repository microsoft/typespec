// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using Microsoft.TypeSpec.Generator.Customizations;
namespace Sample.Models
{
    public partial class ExplicitChild { [CodeGenMember("other")] public string Name { get; set; } }
    public partial class SafeChild { [CodeGenMember("other")] public string DetailsName { get; set; } }
}
