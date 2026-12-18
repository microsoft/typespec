// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.TypeSpec.Generator.Primitives
{
    internal readonly record struct TypeNameCandidate(
        string Name,
        string FinalName,
        string OriginalName,
        string FallbackName,
        string Namespace,
        string FinalNamespace,
        bool CanRename,
        bool HasTypeMapping)
    {
        public string DirectName { get; init; } = OriginalName;
        public bool HasLastContract { get; init; }
    }
}
