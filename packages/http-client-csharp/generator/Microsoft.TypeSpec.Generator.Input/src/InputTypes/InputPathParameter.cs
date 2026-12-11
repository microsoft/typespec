// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.TypeSpec.Generator.Input
{
    public sealed class InputPathParameter : InputParameter
    {
        public InputPathParameter(
            string name,
            string? summary,
            string? doc,
            InputType type,
            bool isRequired,
            bool isReadOnly,
            string? access,
            bool allowReserved,
            string serializedName,
            bool isApiVersion,
            InputConstant? defaultValue,
            InputParameterScope scope,
            bool explode,
            bool skipUrlEncoding,
            string? serverUrlTemplate)
            : base(name, summary, doc, type, isRequired, isReadOnly, access, serializedName, isApiVersion, defaultValue, scope)
        {
            Explode = explode;
            AllowReserved = allowReserved;
            SkipUrlEncoding = skipUrlEncoding;
            ServerUrlTemplate = serverUrlTemplate;
        }

        public InputPathParameter(
            string name,
            string? summary,
            string? doc,
            InputType type,
            bool isRequired,
            bool isReadOnly,
            string? access,
            bool allowReserved,
            string serializedName,
            bool isApiVersion,
            InputConstant? defaultValue,
            InputParameterScope scope,
            bool explode,
            bool skipUrlEncoding,
            string? serverUrlTemplate,
            InputPathParameterStyle style)
            : this(name, summary, doc, type, isRequired, isReadOnly, access, allowReserved, serializedName, isApiVersion, defaultValue, scope, explode, skipUrlEncoding, serverUrlTemplate)
        {
            Style = style;
        }

        public bool Explode { get; internal set; }
        /// <summary>
        /// The URI template expansion style, or <see cref="InputPathParameterStyle.Unknown"/> when unavailable.
        /// </summary>
        public InputPathParameterStyle Style { get; internal set; }
        public bool AllowReserved { get; internal set; }
        public bool SkipUrlEncoding { get; internal set; }
        public string? ServerUrlTemplate { get; internal set; }
    }
}
