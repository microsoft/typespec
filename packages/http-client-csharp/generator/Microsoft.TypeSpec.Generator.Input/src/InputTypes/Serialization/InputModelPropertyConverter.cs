// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.TypeSpec.Generator.Input
{
    internal sealed class InputModelPropertyConverter : JsonConverter<InputModelProperty>
    {
        private readonly TypeSpecReferenceHandler _referenceHandler;

        public InputModelPropertyConverter(TypeSpecReferenceHandler referenceHandler)
        {
            _referenceHandler = referenceHandler;
        }

        public override InputModelProperty Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.ReadReferenceAndResolve<InputModelProperty>(_referenceHandler.CurrentResolver) ?? ReadInputModelProperty(ref reader, null, null, options, _referenceHandler.CurrentResolver);

        public override void Write(Utf8JsonWriter writer, InputModelProperty value, JsonSerializerOptions options)
            => throw new NotSupportedException("Writing not supported");

        internal static InputModelProperty ReadInputModelProperty(ref Utf8JsonReader reader, string? id, string? name, JsonSerializerOptions options, ReferenceResolver resolver)
        {
            if (id == null)
            {
                reader.TryReadReferenceId(ref id);
            }

            id = id ?? throw new JsonException();

            // create an empty model property to resolve circular references
            var property = new InputModelProperty(
                name: null!,
                summary: null,
                doc: null,
                type: null!,
                isRequired: false,
                isReadOnly: false,
                access: null,
                isDiscriminator: false,
                serializedName: null!,
                isHttpMetadata: false,
                isApiVersion: false,
                defaultValue: null,
                serializationOptions: null!,
                encode: null,
                apiVersions: []);
            resolver.AddReference(id, property);

            string? kind = null;
            string? summary = null;
            string? originalName = null;
            string? doc = null;
            string? deprecation = null;
            string? serializedName = null;
            bool isApiVersion = false;
            InputConstant? defaultValue = null;
            InputType? propertyType = null;
            bool isReadOnly = false;
            bool isOptional = false;
            bool? isRequiredInConstructor = null;
            bool isHttpMetadata = false;
            string? access = null;
            bool isDiscriminator = false;
            IReadOnlyList<InputDecoratorInfo>? decorators = null;
            InputSerializationOptions? serializationOptions = null;
            string? encodeString = null;
            bool isExactName = false;
            bool flatten = false;
            IReadOnlyList<string>? apiVersions = null;
            InputExperimentalDetails? experimental = null;

            while (reader.TokenType != JsonTokenType.EndObject)
            {
                var isKnownProperty = reader.TryReadReferenceId(ref id)
                    || reader.TryReadString("name", ref name)
                    || reader.TryReadString("originalName", ref originalName)
                    || reader.TryReadString("kind", ref kind)
                    || reader.TryReadComplexType("apiVersions", options, ref apiVersions)
                    || reader.TryReadString("summary", ref summary)
                    || reader.TryReadString("doc", ref doc)
                    || reader.TryReadString("deprecation", ref deprecation)
                    || reader.TryReadComplexType("type", options, ref propertyType)
                    || reader.TryReadBoolean("readOnly", ref isReadOnly)
                    || reader.TryReadBoolean("flatten", ref flatten)
                    || reader.TryReadBoolean("isHttpMetadata", ref isHttpMetadata)
                    || reader.TryReadBoolean("optional", ref isOptional)
                    || reader.TryReadNullableBoolean("requiredInConstructor", ref isRequiredInConstructor)
                    || reader.TryReadString("access", ref access)
                    || reader.TryReadBoolean("discriminator", ref isDiscriminator)
                    || reader.TryReadComplexType("decorators", options, ref decorators)
                    || reader.TryReadComplexType("experimental", options, ref experimental)
                    || reader.TryReadString("serializedName", ref serializedName)
                    || reader.TryReadBoolean("isApiVersion", ref isApiVersion)
                    || reader.TryReadComplexType("defaultValue", options, ref defaultValue)
                    || reader.TryReadComplexType("serializationOptions", options, ref serializationOptions)
                    || reader.TryReadString("encode", ref encodeString)
                    || reader.TryReadBoolean("isExactName", ref isExactName);

                if (!isKnownProperty)
                {
                    reader.SkipProperty();
                }
            }

            property.Name = name ?? throw new JsonException($"{nameof(InputModelProperty)} must have a name.");
            property.OriginalName = originalName ?? property.Name;
            property.Summary = summary;
            property.Doc = doc;
            property.Deprecation = deprecation;
            property.Type = propertyType ?? throw new JsonException($"{nameof(InputModelProperty)} must have a property type.");
            property.IsRequired = !isOptional;
            property.IsRequiredInConstructor = isRequiredInConstructor;
            property.IsReadOnly = isReadOnly;
            property.Flatten = flatten;
            property.IsHttpMetadata = isHttpMetadata;
            property.Access = access;
            property.IsDiscriminator = isDiscriminator;
            property.Decorators = decorators ?? [];
            property.SerializationOptions = serializationOptions;
            property.SerializedName = serializedName ?? serializationOptions?.Json?.Name ?? name;
            property.IsApiVersion = isApiVersion;
            property.DefaultValue = defaultValue;
            property.Encode = Enum.TryParse<ArrayKnownEncoding>(encodeString, ignoreCase: true, out var encode) ? encode : null;
            property.IsExactName = isExactName;
            property.ApiVersions = apiVersions ?? [];
            property.Experimental = experimental;

            return property;
        }
    }
}
