// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public readonly partial struct IPUrlKind
    {
        [CodeGenMember("CallbackUrlValue")]
        public static IPUrlKind CustomCallback { get; }

        [CodeGenMember("IPCallbackUrls")]
        public static IPUrlKind CustomIPUrls { get; }
    }
}
