// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;

namespace Microsoft.TypeSpec.Generator.ClientModel
{
    /// <summary>
    /// Generates a ConfigurationSchema.json file for JSON IntelliSense support in appsettings.json.
    /// The schema defines well-known client names and their configuration properties.
    /// Common definitions (credential, options) are inherited from the System.ClientModel base schema
    /// and not duplicated here. Only additional types specific to the generated client (e.g., enums,
    /// custom models) are defined locally.
    /// </summary>
    internal static class ConfigurationSchemaGenerator
    {
        internal const string DefaultSectionName = "Clients";
        internal const string DefaultOptionsRef = "options";

        private static readonly JsonSerializerOptions s_jsonOptions = new()
        {
            WriteIndented = true
        };

        /// <summary>
        /// Generates the ConfigurationSchema.json content based on the output library's type providers.
        /// Returns null if no clients with <see cref="ClientSettingsProvider"/> are found.
        /// </summary>
        internal static string? Generate(OutputLibrary output, string sectionName = DefaultSectionName, string optionsRef = DefaultOptionsRef)
        {
            var clientsWithSettings = output.TypeProviders
                .OfType<ClientProvider>()
                .Where(c => c.ClientSettings != null && c.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public))
                .ToList();

            if (clientsWithSettings.Count == 0)
            {
                return null;
            }

            var schema = BuildSchema(clientsWithSettings, sectionName, optionsRef);
            return JsonSerializer.Serialize(schema, s_jsonOptions).ReplaceLineEndings("\n") + "\n";
        }

        private static JsonObject BuildSchema(
            List<ClientProvider> clients,
            string sectionName,
            string optionsRef)
        {
            // Collect local definitions for non-base types during schema generation
            var localDefinitions = new Dictionary<string, JsonObject>();
            var clientProperties = new JsonObject();

            foreach (var client in clients)
            {
                var clientEntry = BuildClientEntry(client, optionsRef, localDefinitions);
                clientProperties[client.Name] = clientEntry;
            }

            var schema = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    [sectionName] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = clientProperties,
                        ["additionalProperties"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["description"] = "Configuration for a named client instance."
                        }
                    }
                }
            };

            // Add local definitions only for types not covered by the base schema
            if (localDefinitions.Count > 0)
            {
                var definitions = new JsonObject();
                foreach (var (name, definition) in localDefinitions.OrderBy(kvp => kvp.Key))
                {
                    definitions[name] = definition;
                }
                schema["definitions"] = definitions;
            }

            return schema;
        }

        private static JsonObject BuildClientEntry(ClientProvider client, string optionsRef, Dictionary<string, JsonObject> localDefinitions)
        {
            var settings = client.ClientSettings!;
            var properties = new JsonObject();
            // Track generated property names (before custom code renames) to match the
            // custom constructor parameter filtering in ClientSettingsProvider.
            var knownProps = new HashSet<string> { "Credential", "Options" };

            // Add endpoint property (Name is already transformed by PropertyProvider construction).
            // Schema keys use the effective settings property names, honoring custom code renames.
            if (settings.EndpointProperty != null)
            {
                properties[settings.GetSettingPropertyName(settings.EndpointProperty.Name)] = BuildPropertySchema(settings.EndpointProperty, localDefinitions);
                knownProps.Add(settings.EndpointProperty.Name);
            }

            // Use the same projection as settings declarations and BindCore before custom renames.
            foreach (var param in settings.OtherRequiredParams)
            {
                var propName = client.GetClientParameterPropertyName(settings, param);
                properties[settings.GetSettingPropertyName(propName)] = GetJsonSchemaForType(param.Type, localDefinitions);
                knownProps.Add(propName);
            }

            // Add custom constructor parameters from custom code (e.g., hand-written constructors
            // added via partial classes) that are not already covered by generated parameters.
            // Only consider public constructors — internal/private constructors contain infrastructure
            // parameters (pipeline, key credentials, etc.) that are not suitable for configuration.
            var customConstructors = client.CustomCodeView?.Constructors;
            if (customConstructors != null)
            {
                foreach (var ctor in customConstructors)
                {
                    if (!ctor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) ||
                        settings.HasSettingsParameter(ctor))
                    {
                        continue;
                    }

                    foreach (var param in ctor.Signature.Parameters)
                    {
                        var propName = param.Name.ToIdentifierName();
                        if (!knownProps.Contains(propName) &&
                            !ClientSettingsProvider.IsStandardParameterType(param.Type))
                        {
                            properties[settings.GetSettingPropertyName(propName)] = GetJsonSchemaForType(param.Type, localDefinitions);
                            knownProps.Add(propName);
                        }
                    }
                }
            }

            // Add credential reference (defined in System.ClientModel base schema)
            properties["Credential"] = new JsonObject
            {
                ["$ref"] = "#/definitions/credential"
            };

            // Add options
            properties[settings.GetSettingPropertyName("Options")] = BuildOptionsSchema(client, optionsRef, localDefinitions);

            return new JsonObject
            {
                ["type"] = "object",
                ["description"] = $"Configuration for {client.Name}.",
                ["properties"] = properties
            };
        }

        private static JsonObject BuildOptionsSchema(ClientProvider client, string optionsRef, Dictionary<string, JsonObject> localDefinitions)
        {
            var clientOptions = client.EffectiveClientOptions;
            if (clientOptions == null)
            {
                return new JsonObject
                {
                    ["$ref"] = $"#/definitions/{optionsRef}"
                };
            }

            // Build a named local definition for this client's options type that inherits from the base options.
            // This follows the same pattern used in the Azure emitter where client options types extend the
            // core options type using allOf.
            var optionsTypeName = clientOptions.Name;
            var definitionName = optionsTypeName.Length > 1
                ? char.ToLowerInvariant(optionsTypeName[0]) + optionsTypeName.Substring(1)
                : optionsTypeName.ToLowerInvariant();

            if (!localDefinitions.ContainsKey(definitionName))
            {
                // Service version properties are internal in the generated code, but the generated options
                // configuration constructor still binds them (e.g. "Options:Version"), so expose them
                // as optional strings, restricted to the supported service versions when all are known.
                // A custom configuration constructor may bind them differently or not at all, so in that
                // case only its public properties below are described.
                var extensionProperties = new JsonObject();
                if (clientOptions.VersionProperties is { } versionProperties &&
                    clientOptions.BindsVersionPropertiesFromConfiguration)
                {
                    foreach (var (serviceVersionEnum, versionProperty) in versionProperties.OrderBy(kvp => kvp.Value.Name))
                    {
                        extensionProperties[versionProperty.Name] = BuildServiceVersionSchema(
                            clientOptions.GetKnownServiceVersionValues(serviceVersionEnum));
                    }
                }

                // Get client-specific option properties (public, non-version properties)
                var customProperties = clientOptions.Properties
                    .Where(p => p.Modifiers.HasFlag(MethodSignatureModifiers.Public) && !extensionProperties.ContainsKey(p.Name))
                    .ToList();

                // Also include custom code properties (e.g., hand-written properties added via partial classes)
                // that are not already in the generated properties set.
                var generatedPropNames = new HashSet<string>(customProperties.Select(p => p.Name));
                generatedPropNames.UnionWith(extensionProperties.Select(kvp => kvp.Key));
                var customCodeProperties = clientOptions.CustomCodeView?.Properties;
                if (customCodeProperties != null)
                {
                    foreach (var prop in customCodeProperties)
                    {
                        if (prop.Modifiers.HasFlag(MethodSignatureModifiers.Public) &&
                            !generatedPropNames.Contains(prop.Name))
                        {
                            customProperties.Add(prop);
                            generatedPropNames.Add(prop.Name);
                        }
                    }
                }

                var allOfArray = new JsonArray
                {
                    new JsonObject { ["$ref"] = $"#/definitions/{optionsRef}" }
                };

                foreach (var prop in customProperties)
                {
                    extensionProperties[prop.Name] = GetJsonSchemaForType(prop.Type, localDefinitions);
                }

                if (extensionProperties.Count > 0)
                {
                    allOfArray.Add(new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = extensionProperties
                    });
                }

                localDefinitions[definitionName] = new JsonObject
                {
                    ["allOf"] = allOfArray
                };
            }

            return new JsonObject
            {
                ["$ref"] = $"#/definitions/{definitionName}"
            };
        }

        private static JsonObject BuildServiceVersionSchema(IReadOnlyList<string>? knownValues)
        {
            var schema = new JsonObject { ["type"] = "string" };
            if (knownValues is null)
            {
                // The accepted versions are not all known, so describe the key without restricting its values.
                return schema;
            }

            // Use the wire values (e.g. "2026-10-01-preview") rather than the C# member names,
            // since these are the values the options configuration constructor binds.
            var values = new JsonArray();
            foreach (var value in knownValues.Distinct())
            {
                values.Add(JsonValue.Create(value));
            }

            schema["enum"] = values;
            return schema;
        }

        private static JsonObject BuildPropertySchema(PropertyProvider property, Dictionary<string, JsonObject> localDefinitions)
        {
            var schema = GetJsonSchemaForType(property.Type, localDefinitions);

            if (property.Description != null)
            {
                var descriptionText = property.Description.ToString();
                if (!string.IsNullOrEmpty(descriptionText))
                {
                    schema["description"] = descriptionText;
                }
            }

            return schema;
        }

        internal static JsonObject GetJsonSchemaForType(CSharpType type, Dictionary<string, JsonObject>? localDefinitions = null)
        {
            // Unwrap nullable types
            var effectiveType = type.IsNullable ? type.WithNullable(false) : type;

            // Handle non-framework types
            if (!effectiveType.IsFrameworkType)
            {
                if (effectiveType.IsEnum)
                {
                    return GetJsonSchemaForEnum(effectiveType, localDefinitions);
                }

                if (effectiveType.IsStruct)
                {
                    // Non-enum struct — look up custom code constructor to determine the underlying type
                    return GetJsonSchemaForNonEnumStruct(effectiveType, localDefinitions);
                }

                return GetJsonSchemaForModel(effectiveType, localDefinitions);
            }

            // Handle collection types
            if (effectiveType.IsList)
            {
                return BuildArraySchema(effectiveType, localDefinitions);
            }

            var frameworkType = effectiveType.FrameworkType;

            if (frameworkType == typeof(string))
            {
                return new JsonObject { ["type"] = "string" };
            }
            if (frameworkType == typeof(bool))
            {
                return new JsonObject { ["type"] = "boolean" };
            }
            if (frameworkType == typeof(int) || frameworkType == typeof(long))
            {
                return new JsonObject { ["type"] = "integer" };
            }
            if (frameworkType == typeof(float) || frameworkType == typeof(double))
            {
                return new JsonObject { ["type"] = "number" };
            }
            if (frameworkType == typeof(Uri))
            {
                return new JsonObject { ["type"] = "string", ["format"] = "uri" };
            }
            if (frameworkType == typeof(TimeSpan))
            {
                return new JsonObject { ["type"] = "string" };
            }

            return new JsonObject { ["type"] = "object" };
        }

        private static JsonObject GetJsonSchemaForEnum(CSharpType enumType, Dictionary<string, JsonObject>? localDefinitions)
        {
            // Search both top-level and nested types (e.g., service version enums nested in options) in a single pass
            var enumProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .SelectMany(t => new[] { t }.Concat(t.NestedTypes))
                .OfType<EnumProvider>()
                .FirstOrDefault(e => e.Type.Equals(enumType));

            if (enumProvider != null)
            {
                var values = new JsonArray();
                foreach (var member in enumProvider.EnumValues)
                {
                    values.Add(JsonValue.Create(member.Value?.ToString()));
                }

                JsonObject enumSchema;
                if (enumType.IsStruct)
                {
                    // Extensible enum — use anyOf to allow known values + custom strings
                    enumSchema = new JsonObject
                    {
                        ["anyOf"] = new JsonArray
                        {
                            new JsonObject { ["enum"] = values },
                            new JsonObject { ["type"] = "string" }
                        }
                    };
                }
                else
                {
                    // Fixed enum
                    enumSchema = new JsonObject { ["enum"] = values };
                }

                // Register as a local definition if we're collecting them
                if (localDefinitions != null)
                {
                    var name = enumProvider.Name;
                    var definitionName = name.Length > 1
                        ? char.ToLowerInvariant(name[0]) + name.Substring(1)
                        : name.ToLowerInvariant();
                    if (!localDefinitions.ContainsKey(definitionName))
                    {
                        localDefinitions[definitionName] = enumSchema;
                    }
                    return new JsonObject { ["$ref"] = $"#/definitions/{definitionName}" };
                }

                return enumSchema;
            }

            // Fallback: just string
            return new JsonObject { ["type"] = "string" };
        }

        private static JsonObject GetJsonSchemaForNonEnumStruct(CSharpType structType, Dictionary<string, JsonObject>? localDefinitions)
        {
            // Look up the struct's constructor to determine the underlying value type
            var underlyingType = ClientSettingsProvider.TryGetStructUnderlyingType(structType);

            if (underlyingType != null)
            {
                var ft = underlyingType.FrameworkType;
                if (ft == typeof(string))
                {
                    return new JsonObject { ["type"] = "string" };
                }
                if (ft == typeof(int) || ft == typeof(long))
                {
                    return new JsonObject { ["type"] = "integer" };
                }
                if (ft == typeof(float) || ft == typeof(double))
                {
                    return new JsonObject { ["type"] = "number" };
                }
            }

            // Fallback: treat as object to be consistent with AppendComplexObjectBinding
            return new JsonObject { ["type"] = "object" };
        }

        private static JsonObject GetJsonSchemaForModel(CSharpType modelType, Dictionary<string, JsonObject>? localDefinitions)
        {
            // Search for the model provider in the output library
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .SelectMany(t => new[] { t }.Concat(t.NestedTypes))
                .FirstOrDefault(m => m is ModelProvider && m.Type.Equals(modelType));

            if (modelProvider != null)
            {
                var name = modelProvider.Name;
                var definitionName = name.Length > 1
                    ? char.ToLowerInvariant(name[0]) + name.Substring(1)
                    : name.ToLowerInvariant();

                if (localDefinitions != null && !localDefinitions.ContainsKey(definitionName))
                {
                    var modelProperties = new JsonObject();
                    foreach (var prop in modelProvider.Properties
                        .Where(p => p.Modifiers.HasFlag(MethodSignatureModifiers.Public)))
                    {
                        modelProperties[prop.Name] = GetJsonSchemaForType(prop.Type, localDefinitions);
                    }

                    var modelSchema = new JsonObject { ["type"] = "object" };
                    if (modelProperties.Count > 0)
                    {
                        modelSchema["properties"] = modelProperties;
                    }

                    localDefinitions[definitionName] = modelSchema;
                }

                if (localDefinitions != null)
                {
                    return new JsonObject { ["$ref"] = $"#/definitions/{definitionName}" };
                }
            }

            return new JsonObject { ["type"] = "object" };
        }

        private static JsonObject BuildArraySchema(CSharpType listType, Dictionary<string, JsonObject>? localDefinitions)
        {
            if (listType.Arguments.Count > 0)
            {
                return new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = GetJsonSchemaForType(listType.Arguments[0], localDefinitions)
                };
            }

            return new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "string" }
            };
        }
    }
}
