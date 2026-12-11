// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using Microsoft.TypeSpec.Generator.Customizations;
namespace Sample.Models
{
    public partial class PublicOwner { [CodeGenMember("details")] public Details Details { get; set; } }
    public partial class PrivateOwner { [CodeGenMember("details")] public Details Details { get; private set; } }
    public partial class InitOwner { [CodeGenMember("details")] public Details Details { get; init; } }
}
