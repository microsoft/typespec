// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using Microsoft.TypeSpec.Generator.Customizations;
namespace Sample.Models
{
    public partial class PublicDetails { [CodeGenMember("value")] public string RenamedValue { get; set; } }
    public partial class PrivateDetails { [CodeGenMember("value")] public string RenamedValue { get; private set; } }
    public partial class InitDetails { [CodeGenMember("value")] public string RenamedValue { get; init; } }
}
