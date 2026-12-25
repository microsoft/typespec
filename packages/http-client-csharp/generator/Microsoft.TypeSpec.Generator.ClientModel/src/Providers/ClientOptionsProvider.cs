// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Shared;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    public class ClientOptionsProvider : TypeProvider
    {
        private const string VersionSuffix = "Version";
        private const string ApiVersionSuffix = "ApiVersion";
        private const string LatestPrefix = "Latest";
        private const string LatestVersionFieldName = $"{LatestPrefix}{VersionSuffix}";

        private readonly InputClient _inputClient;
        private readonly ClientProvider _clientProvider;
        private readonly Lazy<Dictionary<InputEnumType, EnumProvider>?> _serviceVersionsEnums;
        private static ClientOptionsProvider? _singletonInstance;
        // All clients sharing the singleton are tracked so its accessibility reflects every owner.
        private static readonly List<ClientProvider> _singletonClientProviders = [];

        internal ClientOptionsProvider(InputClient inputClient, ClientProvider clientProvider)
        {
            _inputClient = inputClient;
            _clientProvider = clientProvider;
            _serviceVersionsEnums = new(BuildServiceVersionsEnums);
        }

        private Dictionary<InputEnumType, EnumProvider>? BuildServiceVersionsEnums()
        {
            List<InputEnumType> inputEnums = [.. _inputClient.Parameters
                    .Where(p => p.IsApiVersion && p.Type is InputEnumType)
                    .Select(p => (InputEnumType)p.Type)];
            if (inputEnums.Count == 0)
            {
                inputEnums = [.. ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Enums
                        .Where(e => e.Usage.HasFlag(InputModelTypeUsage.ApiVersionEnum))];
            }

            if (inputEnums.Count > 0)
            {
                Dictionary<InputEnumType, EnumProvider> serviceVersionsEnums = [];
                foreach (var inputEnum in inputEnums)
                {
                    var enumProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateEnum(inputEnum, this);
                    if (enumProvider != null)
                    {
                        // Ensure the service version enum uses the same namespace as the options class since it is nested.
                        enumProvider.Update(@namespace: Type.Namespace);
                        serviceVersionsEnums.Add(inputEnum, enumProvider);
                    }

                    // Only create one version property for single service clients
                    if (!_inputClient.IsMultiServiceClient)
                    {
                        break;
                    }
                }

                return serviceVersionsEnums;
            }

            return null;
        }

        /// <summary>
        /// Factory method to create a ClientOptionsProvider instance.
        /// Returns a singleton instance when there are multiple root clients and the client has no custom parameters.
        /// Otherwise, creates a new instance specific to the client.
        /// </summary>
        /// <param name="inputClient">The input client.</param>
        /// <param name="clientProvider">The client provider.</param>
        /// <returns>A ClientOptionsProvider instance.</returns>
        public static ClientOptionsProvider CreateClientOptionsProvider(InputClient inputClient, ClientProvider clientProvider)
        {
            if (UseSingletonInstance(inputClient))
            {
                if (_singletonInstance == null)
                {
                    _singletonClientProviders.Clear();
                    _singletonInstance = new ClientOptionsProvider(inputClient, clientProvider);
                }
                if (!_singletonClientProviders.Contains(clientProvider))
                {
                    _singletonClientProviders.Add(clientProvider);
                }
                return _singletonInstance;
            }

            // Create client-specific instance
            return new ClientOptionsProvider(inputClient, clientProvider);
        }

        /// <summary>
        /// Determines if a client can share the singleton options instance.
        /// Multi-service clients always need their own options type for service-specific API version properties.
        /// Only optional parameters with default values that become properties on the options class
        /// should trigger a separate client-specific options type.
        /// </summary>
        /// <param name="inputClient">The input client to check.</param>
        /// <returns>True if the client can share the singleton options instance, false otherwise.</returns>
        internal static bool UseSingletonInstance(InputClient inputClient)
        {
            var rootClients = ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.RootClients;
            if (rootClients.Count <= 1)
            {
                // Only one root client, no need for singleton
                return false;
            }

            // Multi-service clients need their own options type for service-specific API version properties
            if (inputClient.IsMultiServiceClient)
            {
                return false;
            }

            // Library spans multiple services (e.g. multiple @service-decorated namespaces without
            // an explicit @client decorator, producing one single-service root client per service).
            // Each root client needs its own options type for its service-specific API version.
            int apiVersionEnumCount = 0;
            foreach (var inputEnum in ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Enums)
            {
                if (inputEnum.Usage.HasFlag(InputModelTypeUsage.ApiVersionEnum))
                {
                    apiVersionEnumCount++;
                    if (apiVersionEnumCount > 1)
                    {
                        return false;
                    }
                }
            }

            foreach (var parameter in ScmCodeModelGenerator.Instance.TypeFactory.GetClientInitializationParameters(inputClient))
            {
                // Check if parameter is NOT an ApiVersion or Endpoint parameter
                if (!parameter.IsApiVersion)
                {
                    if (parameter is InputEndpointParameter endpointParam)
                    {
                        // Endpoint parameters are standard
                        if (!endpointParam.IsEndpoint)
                        {
                            return false; // Found a non-standard endpoint parameter
                        }
                    }
                    else if (parameter.DefaultValue != null)
                    {
                        // Found a non-ApiVersion, non-Endpoint optional parameter that will become
                        // a property on the options class — requires a separate client-specific options type.
                        return false;
                    }
                    // Required parameters (DefaultValue == null) are inlined as constructor parameters
                    // on the client and do not become properties on the options class,
                    // so they should not trigger a separate client-specific options type.
                }
            }
            return true;
        }

        internal IReadOnlyDictionary<EnumProvider, PropertyProvider>? VersionProperties => field ??= BuildVersionProperties();

        /// <summary>
        /// Whether the generated <see cref="IConfigurationSection"/> constructor that binds <see cref="VersionProperties"/>
        /// is emitted. Custom code replaces it by declaring a constructor with the same signature, or removes it with
        /// <c>CodeGenSuppress</c>; the version keys read from configuration are then unknown.
        /// </summary>
        internal bool BindsVersionPropertiesFromConfiguration => _bindsVersionPropertiesFromConfiguration ??= BuildBindsVersionPropertiesFromConfiguration();
        private bool? _bindsVersionPropertiesFromConfiguration;

        private bool BuildBindsVersionPropertiesFromConfiguration() =>
            VersionProperties != null &&
            Constructors.Any(c => c.Signature.Parameters.Any(p => p.Type.Equals(ClientSettingsProvider.IConfigurationSectionType)));

        /// <summary>
        /// Gets the service version strings of <paramref name="serviceVersionEnum"/>, or <c>null</c> if any of them is unknown.
        /// A version declared only in custom code has no version string in the input, so the generator falls back to the
        /// member's C# name (e.g. <c>V2022_05_13</c>), which is not a valid service version.
        /// </summary>
        internal IReadOnlyList<string>? GetKnownServiceVersionValues(EnumProvider serviceVersionEnum)
        {
            var inputValues = new HashSet<string>(StringComparer.Ordinal);
            if (_serviceVersionsEnums.Value is { } serviceVersionsEnums)
            {
                foreach (var (inputEnum, enumProvider) in serviceVersionsEnums)
                {
                    if (enumProvider == serviceVersionEnum)
                    {
                        inputValues.UnionWith(inputEnum.Values.Select(v => v.Value).OfType<string>());
                    }
                }
            }

            var values = new List<string>(serviceVersionEnum.EnumValues.Count);
            foreach (var member in serviceVersionEnum.EnumValues)
            {
                if (member.Value is not string value ||
                    (value == member.Name && !inputValues.Contains(value)))
                {
                    return null;
                }
                values.Add(value);
            }

            return values;
        }

        private Dictionary<EnumProvider, PropertyProvider>? BuildVersionProperties()
        {
            var serviceVersionsEnums = _serviceVersionsEnums.Value;
            if (serviceVersionsEnums is null)
            {
                return null;
            }

            var properties = new Dictionary<EnumProvider, PropertyProvider>(serviceVersionsEnums.Count);
            foreach (var (inputEnum, enumProvider) in serviceVersionsEnums)
            {
                string versionPropertyName;
                if (!_inputClient.IsMultiServiceClient)
                {
                    versionPropertyName = VersionSuffix;
                }
                else
                {
                    var serviceNamespace = inputEnum.Namespace;
                    if (!string.IsNullOrEmpty(serviceNamespace) &&
                        ClientHelper.HasLastSegmentCollision(serviceNamespace, inputEnum, serviceVersionsEnums.Keys))
                    {
                        // Last segment collides — find the shortest unique namespace suffix.
                        string uniquePrefix = ClientHelper.GetShortestUniqueNamespacePrefix(serviceNamespace, inputEnum, serviceVersionsEnums.Keys);
                        versionPropertyName = $"{uniquePrefix.ToIdentifierName()}{ApiVersionSuffix}";
                    }
                    else
                    {
                        versionPropertyName = ClientHelper.BuildNameForService(serviceNamespace ?? string.Empty, string.Empty, ApiVersionSuffix);
                    }
                }

                var versionProperty = new PropertyProvider(
                    null,
                    MethodSignatureModifiers.Internal,
                    typeof(string),
                    versionPropertyName,
                    new AutoPropertyBody(false),
                    this);
                properties.Add(enumProvider, versionProperty);
            }

            return properties;
        }
        private IReadOnlyDictionary<FieldProvider, EnumProvider>? LatestVersionsFields => field ??= BuildLatestVersionsFields();

        private Dictionary<FieldProvider, EnumProvider>? BuildLatestVersionsFields()
        {
            var serviceVersionsEnums = _serviceVersionsEnums.Value;
            if (serviceVersionsEnums is null)
            {
                return null;
            }

            Dictionary<FieldProvider, EnumProvider> latestVersionFields = new(serviceVersionsEnums.Count);
            foreach (var (inputEnum, enumProvider) in serviceVersionsEnums)
            {
                string fieldName;
                if (!_inputClient.IsMultiServiceClient)
                {
                    fieldName = LatestVersionFieldName;
                }
                else
                {
                    var serviceNamespace = inputEnum.Namespace;
                    if (!string.IsNullOrEmpty(serviceNamespace) &&
                        ClientHelper.HasLastSegmentCollision(serviceNamespace, inputEnum, serviceVersionsEnums.Keys))
                    {
                        // Last segment collides — find the shortest unique namespace suffix.
                        string uniquePrefix = ClientHelper.GetShortestUniqueNamespacePrefix(serviceNamespace, inputEnum, serviceVersionsEnums.Keys);
                        fieldName = $"{LatestPrefix}{uniquePrefix.ToIdentifierName()}{VersionSuffix}";
                    }
                    else
                    {
                        fieldName = ClientHelper.BuildNameForService(serviceNamespace ?? string.Empty, LatestPrefix, VersionSuffix);
                    }
                }
                var field = new FieldProvider(
                    modifiers: FieldModifiers.Private | FieldModifiers.Const,
                    type: enumProvider.Type,
                    name: fieldName,
                    enclosingType: this,
                    initializationValue: Static(enumProvider.Type).Property(enumProvider.EnumValues[^1].Name));
                field.Update(suppressions: ExperimentalApiHelpers.GetMemberSuppressions(enumProvider.EnumValues[^1].Field));

                latestVersionFields.Add(field, enumProvider);
            }

            return latestVersionFields;
        }

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", $"{Name}.cs");

        // TODO https://github.com/microsoft/typespec/issues/11181: Remove this once generated source parity no longer depends on internal ClientOptions XML docs.
        protected override bool ShouldWriteTypeXmlDocs => CustomCodeView is null;

        protected override TypeSignatureModifiers BuildDeclarationModifiers()
        {
            if (this == _singletonInstance)
            {
                foreach (var clientProvider in _singletonClientProviders)
                {
                    if (clientProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public))
                    {
                        return TypeSignatureModifiers.Public;
                    }
                }

                return TypeSignatureModifiers.Internal;
            }

            return GetAccessibilityModifiers(_clientProvider.DeclarationModifiers);
        }

        private static TypeSignatureModifiers GetAccessibilityModifiers(TypeSignatureModifiers modifiers)
            => modifiers & (TypeSignatureModifiers.Public | TypeSignatureModifiers.Internal | TypeSignatureModifiers.Protected | TypeSignatureModifiers.Private);

        protected override string BuildName()
            => GetGeneratedName(_inputClient, _clientProvider.Name);

        internal static string GetGeneratedName(InputClient inputClient, string clientName)
        {
            if (UseSingletonInstance(inputClient))
            {
                // Use namespace-based naming for singleton
                return $"{ScmCodeModelGenerator.Instance.TypeFactory.ServiceName}ClientOptions";
            }

            // Use client-specific naming
            return $"{clientName}Options";
        }

        protected override string BuildNamespace() => _clientProvider.Type.Namespace;

        protected override FormattableString BuildDescription()
        {
            if (this == _singletonInstance)
            {
                return $"Client options for clients in this library.";
            }

            return $"Client options for {_clientProvider.Type:C}.";
        }

        protected override CSharpType BuildBaseType()
        {
            return ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsType;
        }

        protected override FieldProvider[] BuildFields()
        {
            if (LatestVersionsFields is null)
            {
                return [];
            }

            return [.. LatestVersionsFields.Keys.OrderBy(f => f.Name)];
        }

        protected override TypeProvider[] BuildNestedTypes()
        {
            var serviceVersionsEnums = _serviceVersionsEnums.Value;
            if (serviceVersionsEnums is null)
            {
                return [];
            }

            return [.. serviceVersionsEnums.Values.OrderBy(e => e.Name)];
        }

        protected override ConstructorProvider[] BuildConstructors()
        {
            var configSectionCtor = BuildConfigurationSectionConstructor();

            if (LatestVersionsFields is null)
            {
                var defaultCtor = new ConstructorProvider(
                    new ConstructorSignature(Type, $"Initializes a new instance of {_clientProvider.Name}Options.", MethodSignatureModifiers.Public, []),
                    MethodBodyStatement.Empty,
                    this);
                return [defaultCtor, configSectionCtor];
            }

            var constructorBody = new List<MethodBodyStatement>();
            var constructorParameters = new List<ParameterProvider>();
            foreach (var (latestVersionField, serviceVersionEnum) in LatestVersionsFields)
            {
                if (VersionProperties is null ||
                    !VersionProperties.TryGetValue(serviceVersionEnum, out PropertyProvider? versionProperty))
                {
                    continue;
                }

                string versionParameterName = "version";
                FormattableString versionParamDescription = $"The service version";
                if (_inputClient.IsMultiServiceClient)
                {
                    versionParameterName = serviceVersionEnum.Name.ToVariableName();
                    versionParamDescription = $"The {serviceVersionEnum.Name} service version";
                }

                var versionParam = new ParameterProvider(
                    versionParameterName,
                    versionParamDescription,
                    serviceVersionEnum.Type,
                    defaultValue: latestVersionField);
                constructorParameters.Add(versionParam);

                var enumValues = serviceVersionEnum.EnumValues;
                var switchCases = new List<SwitchCaseExpression>(enumValues.Count + 1);
                foreach (var serviceVersionMember in enumValues)
                {
                    // ServiceVersion.Version => "version"
                    switchCases.Add(new SwitchCaseExpression(
                        Static(serviceVersionEnum.Type).Property(serviceVersionMember.Name),
                        Literal(serviceVersionMember.Value)));
                }

                switchCases.Add(SwitchCaseExpression.Default(ThrowExpression(New.NotSupportedException(ValueExpression.Empty))));
                constructorBody.Add(ExperimentalApiHelpers.Suppress(
                    versionProperty.Assign(new SwitchExpression(versionParam, [.. switchCases])).Terminate(),
                    enumValues.SelectMany(member => ExperimentalApiHelpers.GetMemberSuppressions(member.Field))));
            }

            var constructor = new ConstructorProvider(
                new ConstructorSignature(Type, $"Initializes a new instance of {_clientProvider.Name}Options.", MethodSignatureModifiers.Public, constructorParameters),
                constructorBody,
                this);
            return [constructor, configSectionCtor];
        }

        private ConstructorProvider BuildConfigurationSectionConstructor()
        {
            var sectionParam = new ParameterProvider(
                "section",
                $"The configuration section.",
                ClientSettingsProvider.IConfigurationSectionType);

            var experimentalAttr = new AttributeStatement(
                typeof(System.Diagnostics.CodeAnalysis.ExperimentalAttribute),
                [Literal(ClientSettingsProvider.ClientSettingsDiagnosticId)]);

            // Set version to latest version before the guard so it is always initialized
            var body = new List<MethodBodyStatement>();
            if (LatestVersionsFields != null && VersionProperties != null)
            {
                foreach (var (_, serviceVersionEnum) in LatestVersionsFields.OrderBy(kvp => kvp.Key.Name))
                {
                    if (VersionProperties.TryGetValue(serviceVersionEnum, out var versionProperty))
                    {
                        var latestVersion = serviceVersionEnum.EnumValues[^1];
                        body.Add(versionProperty.Assign(Literal(latestVersion.Value)).Terminate());
                    }
                }
            }

            // if (section is null || !section.Exists()) { return; }
            var guardCondition = sectionParam.Is(Null).Or(Not(sectionParam.As<IConfigurationSection>().Exists()));
            var guardStatement = new IfStatement(guardCondition) { Return() };

            body.Add(guardStatement);

            // Bind version properties from configuration (after guard, default already set before guard)
            if (LatestVersionsFields != null && VersionProperties != null)
            {
                foreach (var (_, serviceVersionEnum) in LatestVersionsFields.OrderBy(kvp => kvp.Key.Name))
                {
                    if (VersionProperties.TryGetValue(serviceVersionEnum, out var versionProperty))
                    {
                        // if (section["VersionPropertyName"] is string version) { Version = version; }
                        var versionVarDecl = Declare(versionProperty.Name.ToVariableName(), new CSharpType(typeof(string)), out var versionVar);
                        var ifVersionStatement = new IfStatement(new IndexerExpression(sectionParam, Literal(versionProperty.Name)).Is(versionVarDecl));
                        ifVersionStatement.Add(This.Property(versionProperty.Name).Assign(versionVar).Terminate());
                        body.Add(ifVersionStatement);
                    }
                }
            }

            // Build a set of version property names for O(1) lookup
            var versionPropertyNames = VersionProperties?.Values.Select(vp => vp.Name).ToHashSet();

            // Bind non-version properties from configuration using type-aware binding
            foreach (var property in Properties)
            {
                if (versionPropertyNames?.Contains(property.Name) == true)
                {
                    continue;
                }

                ClientSettingsProvider.AppendBindingForProperty(
                    body,
                    sectionParam,
                    property.Name,
                    property.Name.ToVariableName(),
                    property.Type,
                    suppressions: property.Suppressions);
            }

            // Also bind custom code properties (e.g., hand-written properties added via partial classes)
            var generatedPropNames = new HashSet<string>(Properties.Select(p => p.Name));
            if (versionPropertyNames != null)
            {
                generatedPropNames.UnionWith(versionPropertyNames);
            }
            var customCodeProperties = CustomCodeView?.Properties;
            if (customCodeProperties != null)
            {
                foreach (var prop in customCodeProperties)
                {
                    if (prop.Modifiers.HasFlag(MethodSignatureModifiers.Public) &&
                        !generatedPropNames.Contains(prop.Name))
                    {
                        ClientSettingsProvider.AppendBindingForProperty(
                            body,
                            sectionParam,
                            prop.Name,
                            prop.Name.ToVariableName(),
                            prop.Type);
                        generatedPropNames.Add(prop.Name);
                    }
                }
            }

            return new ConstructorProvider(
                new ConstructorSignature(
                    Type,
                    $"Initializes a new instance of {_clientProvider.Name}Options from configuration.",
                    MethodSignatureModifiers.Internal,
                    [sectionParam],
                    attributes: [experimentalAttr],
                    initializer: new ConstructorInitializer(true, [sectionParam])),
                new MethodBodyStatements([.. body]),
                this);
        }

        protected override PropertyProvider[] BuildProperties()
        {
            var properties = VersionProperties is not null
                ? [.. VersionProperties.Values.OrderBy(p => p.Name)]
                : new List<PropertyProvider>();

            foreach (var p in _clientProvider.GetClientInitializationParameters())
            {
                if ((p is not InputEndpointParameter || p is InputEndpointParameter endpointParameter && !endpointParameter.IsEndpoint)
                    && !p.IsApiVersion && p.DefaultValue != null)
                {
                    var type = ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(p.Type)?.PropertyInitializationType;
                    if (type is null)
                    {
                        continue;
                    }

                    FormattableString? description = null;
                    var parameterDescription = DocHelpers.GetDescription(p.Summary, p.Doc);
                    if (parameterDescription is not null)
                    {
                        description = $"{parameterDescription}";
                    }

                    var parameter = _clientProvider.CreateClientParameter(p);
                    if (parameter is null)
                    {
                        continue;
                    }
                    properties.Add(new PropertyProvider(
                        description,
                        MethodSignatureModifiers.Public,
                        type,
                        _clientProvider.GetClientParameterPropertyName(this, parameter),
                        new AutoPropertyBody(true),
                        this,
                        suppressions: ExperimentalApiHelpers.GetReferenceSuppressions(p.Type)));
                }
            }

            return [.. properties];
        }
    }
}
