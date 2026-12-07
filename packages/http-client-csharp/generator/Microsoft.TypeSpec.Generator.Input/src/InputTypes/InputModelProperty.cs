// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Input.Extensions;

namespace Microsoft.TypeSpec.Generator.Input
{
    public class InputModelProperty : InputProperty
    {
        public InputModelProperty(
            string name,
            string? summary,
            string? doc,
            InputType type,
            bool isRequired,
            bool isReadOnly,
            string? access,
            bool isDiscriminator,
            string serializedName,
            bool isHttpMetadata,
            bool isApiVersion,
            InputConstant? defaultValue,
            InputSerializationOptions serializationOptions,
            ArrayKnownEncoding? encode = null,
            IReadOnlyList<string>? apiVersions = null,
            string? deprecation = null)
            : base(name, summary, doc, type, isRequired, isReadOnly, access, serializedName, isApiVersion, defaultValue)
        {
            Name = name;
            OriginalName = name;
            Summary = summary;
            Doc = doc;
            Type = type;
            IsRequired = isRequired;
            IsReadOnly = isReadOnly;
            IsDiscriminator = isDiscriminator;
            IsHttpMetadata = isHttpMetadata;
            SerializationOptions = serializationOptions;
            Encode = encode;
            ApiVersions = apiVersions ?? [];
            Deprecation = deprecation;
        }

        public bool IsDiscriminator { get; internal set; }
        public string? Deprecation { get; internal set; }
        /// <summary>
        /// The property declaration name before client-side renaming.
        /// </summary>
        public string OriginalName { get; internal set; }
        /// <summary>
        /// Overrides constructor requiredness without changing the wire contract.
        /// </summary>
        public bool? IsRequiredInConstructor { get; internal set; }
        public InputSerializationOptions? SerializationOptions { get; internal set; }
        public bool IsHttpMetadata { get; internal set; }
        public ArrayKnownEncoding? Encode { get; internal set; }
        public IReadOnlyList<string> ApiVersions { get; internal set; }

        /// <summary>
        /// Whether TCGC requests explicit flattening. Older code models can carry the legacy
        /// decorator instead of the canonical flatten flag. Automatic safe flattening is independent.
        /// </summary>
        public bool IsFlatteningRequested => Flatten || Decorators.Any(d => d.Name is
            "Azure.ResourceManager.@flattenProperty" or "Azure.ClientGenerator.Core.Legacy.@flattenProperty");

        public bool Flatten { get; internal set; }

        /// <summary>
        /// Updates the properties of the input model property.
        /// </summary>
        /// <param name="name">The new name for the property.</param>
        /// <param name="summary">The new summary for the property.</param>
        /// <param name="doc">The new documentation for the property.</param>
        /// <param name="type">The new type for the property.</param>
        /// <param name="isRequired">The new required status for the property.</param>
        /// <param name="isReadOnly">The new read-only status for the property.</param>
        /// <param name="access">The new access modifier for the property.</param>
        /// <param name="isDiscriminator">The new discriminator status for the property.</param>
        /// <param name="serializedName">The new serialized name for the property.</param>
        /// <param name="serializationOptions">The new serialization options for the property.</param>
        /// <param name="apiVersions">The new API versions for the property.</param>
        /// <param name="isRequiredInConstructor">The new constructor requiredness override.</param>
        /// <param name="originalName">The property declaration name before client-side renaming.</param>
        public void Update(
            string? name = null,
            string? summary = null,
            string? doc = null,
            InputType? type = null,
            bool? isRequired = null,
            bool? isReadOnly = null,
            string? access = null,
            bool? isDiscriminator = null,
            string? serializedName = null,
            bool? isHttpMetadata = null,
            InputSerializationOptions? serializationOptions = null,
            IEnumerable<string>? apiVersions = null,
            bool? isRequiredInConstructor = null,
            string? originalName = null)
        {
            if (name != null)
            {
                Name = name;
            }

            if (originalName != null)
            {
                OriginalName = originalName;
            }

            if (summary != null)
            {
                Summary = summary;
            }

            if (doc != null)
            {
                Doc = doc;
            }

            if (type != null)
            {
                Type = type;
            }

            if (isRequired.HasValue)
            {
                IsRequired = isRequired.Value;
            }

            if (isRequiredInConstructor.HasValue)
            {
                IsRequiredInConstructor = isRequiredInConstructor.Value;
            }

            if (isReadOnly.HasValue)
            {
                IsReadOnly = isReadOnly.Value;
            }

            if (access != null)
            {
                Access = access;
            }

            if (isDiscriminator.HasValue)
            {
                IsDiscriminator = isDiscriminator.Value;
            }

            if (isHttpMetadata.HasValue)
            {
                IsHttpMetadata = isHttpMetadata.Value;
            }

            if (serializedName != null)
            {
                SerializedName = serializedName;
            }

            if (serializationOptions != null)
            {
                SerializationOptions = serializationOptions;
            }

            if (apiVersions != null)
            {
                ApiVersions = [.. apiVersions];
            }
        }
    }
}
