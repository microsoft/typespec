// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.TypeSpec.Generator.ClientModel.Utilities
{
    internal static class DiagnosticCodes
    {
        public const string ClientNamespaceConflict = "client-namespace-conflict";
        public const string SignatureCollision = "signature-collision";
        public const string MissingItemsProperty = "missing-items-property";
        public const string NoMatchingItemsProperty = "no-matching-items-property";
        public const string UnsupportedSerialization = "unsupported-serialization";
        public const string UnsupportedFrameworkType = "unsupported-framework-type";
        public const string UnsupportedClientSettingsParameter = "unsupported-client-settings-parameter";
        public const string UnsupportedStreamingType = "unsupported-streaming-type";
        public const string ContentTypeHeaderUnavailable = "content-type-header-unavailable";
        public const string OptionalParameterWithRequiredParameters = "optional-parameter-with-required-parameters";
    }
}
