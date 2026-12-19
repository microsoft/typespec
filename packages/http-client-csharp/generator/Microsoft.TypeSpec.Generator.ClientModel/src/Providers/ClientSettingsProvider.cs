// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.ClientModel.Utilities;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    public class ClientSettingsProvider : TypeProvider
    {
        internal const string ClientSettingsDiagnosticId = "SCME0002";

        private readonly ClientProvider _clientProvider;
        private readonly Lazy<(ParameterProvider Parameter, PropertyProvider Property)[]> _requiredParameterProperties;
        private readonly HashSet<string> _reportedUnsupportedCustomParameters = [];

#pragma warning disable SCME0002 // ClientSettings is for evaluation purposes only
        internal static readonly CSharpType ClientSettingsType = typeof(ClientSettings);
#pragma warning restore SCME0002

        internal static readonly CSharpType IConfigurationSectionType = typeof(IConfigurationSection);

        internal ClientSettingsProvider(InputClient inputClient, ClientProvider clientProvider)
        {
            _clientProvider = clientProvider;

            var inputEndpointParam = inputClient.Parameters
                .FirstOrDefault(p => p is InputEndpointParameter ep && ep.IsEndpoint) as InputEndpointParameter;

            if (inputEndpointParam != null)
            {
                var endpointType = ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(inputEndpointParam.Type);
                if (endpointType != null)
                {
                    EndpointProperty = new PropertyProvider(
                        null,
                        MethodSignatureModifiers.Public,
                        endpointType.WithNullable(true),
                        GetPropertyName(inputEndpointParam.Name.ToIdentifierName(), inputEndpointParam.Name.ToIdentifierName(), inputEndpointParam.IsExactName),
                        new AutoPropertyBody(true),
                        this,
                        suppressions: ExperimentalApiHelpers.GetReferenceSuppressions(inputEndpointParam.Type));
                }
            }

            // Collect non-endpoint, non-apiVersion required parameters (auth params come separately via InputClient.Auth)
            _requiredParameterProperties = new(() =>
            {
                var parameters = clientProvider.ClientParameters.Where(p =>
                    p.InputParameter is { IsRequired: true, IsApiVersion: false } input && inputClient.Parameters.Contains(input)).ToArray();
                var candidates = new List<(ParameterProvider Parameter, string Name)>(parameters.Length);
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                var previousNames = LastContractView?.Properties.Select(property => property.Name).ToHashSet(StringComparer.Ordinal) ?? [];
                foreach (var parameter in parameters)
                {
                    var input = parameter.InputParameter ?? throw new InvalidOperationException("A client parameter requires input identity.");
                    var originalName = input.Name.ToIdentifierName();
                    var name = parameter.Name.ToIdentifierName();
                    var candidate = GetPropertyName(originalName, name, input.IsExactName, previousNames);
                    candidates.Add((parameter, candidate));
                    counts.TryGetValue(candidate, out var count);
                    counts[candidate] = count + 1;
                }
                var rawNames = parameters.Select(parameter => parameter.InputParameter?.Name.ToIdentifierName())
                    .OfType<string>().ToHashSet(StringComparer.Ordinal);
                var chosenNames = new HashSet<string>(StringComparer.Ordinal) { "Options", "Credential", Name };
                if (EndpointProperty is { } endpoint)
                {
                    chosenNames.Add(endpoint.Name);
                }
                return candidates.Select(candidate =>
                {
                    var parameter = candidate.Parameter;
                    var input = parameter.InputParameter ?? throw new InvalidOperationException("A client parameter requires input identity.");
                    var originalName = input.Name.ToIdentifierName();
                    var name = candidate.Name;
                    if (name != originalName && (counts[name] > 1 || rawNames.Contains(name) || chosenNames.Contains(name)))
                    {
                        name = originalName;
                    }
                    var baseName = name;
                    for (int suffix = 1; chosenNames.Contains(name) || (name != baseName && rawNames.Contains(name)); suffix++)
                    {
                        name = $"{baseName}{suffix}";
                    }
                    chosenNames.Add(name);
                    return (parameter, new PropertyProvider(null, MethodSignatureModifiers.Public,
                        parameter.Type.WithNullable(true), name, new AutoPropertyBody(true), this,
                        suppressions: ExperimentalApiHelpers.GetReferenceSuppressions(input.Type)));
                }).ToArray();
            });
        }

        /// <summary>Gets the endpoint property (name and type) when the client has an endpoint parameter.</summary>
        internal PropertyProvider? EndpointProperty { get; }

        /// <summary>Gets non-endpoint, non-auth required parameters that have settings properties.</summary>
        internal IReadOnlyList<ParameterProvider> OtherRequiredParams => _requiredParameterProperties.Value.Select(pair => pair.Parameter).ToArray();

        internal string GetSettingPropertyName(ParameterProvider parameter)
            => GetSettingPropertyName(_requiredParameterProperties.Value.Single(pair => ReferenceEquals(pair.Parameter, parameter)).Property.Name);

        private string GetPropertyName(string originalName, string name, bool exact, IReadOnlySet<string>? previousNames = null)
            => exact || HasCustomMember(originalName) ||
                (previousNames?.Contains(originalName) ?? LastContractView?.Properties.Any(property => property.Name == originalName) == true)
                ? originalName : name.NormalizeCSharpAcronyms();

        protected override FormattableString BuildDescription()
            => $"Represents the settings used to configure a {_clientProvider.Type:C} that can be loaded from an {IConfigurationSectionType:C}.";

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", $"{Name}.cs");

        protected override string BuildName() => $"{_clientProvider.Name}Settings";

        protected override string BuildNamespace() => _clientProvider.Type.Namespace;

        protected override CSharpType BuildBaseType() => ClientSettingsType;

        protected override IReadOnlyList<MethodBodyStatement> BuildAttributes()
        {
            return [new AttributeStatement(typeof(ExperimentalAttribute), Literal(ClientSettingsDiagnosticId))];
        }

        protected override PropertyProvider[] BuildProperties()
        {
            var properties = new List<PropertyProvider>();

            if (EndpointProperty != null)
            {
                properties.Add(EndpointProperty);
            }

            foreach (var pair in _requiredParameterProperties.Value)
            {
                properties.Add(pair.Property);
            }

            // Include custom constructor parameters from custom code (e.g., hand-written constructors
            // added via partial classes) that are not already covered by generated parameters.
            // Only consider public constructors — internal/private constructors contain infrastructure
            // parameters (pipeline, key credentials, etc.) that are not suitable for configuration binding.
            var customConstructors = _clientProvider.CustomCodeView?.Constructors;
            if (customConstructors != null)
            {
                var knownProps = new HashSet<string>(properties.Select(p => p.Name));
                knownProps.Add("Credential");
                knownProps.Add("Options");
                foreach (var ctor in customConstructors)
                {
                    if (!ctor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) ||
                        HasSettingsParameter(ctor))
                    {
                        continue;
                    }

                    foreach (var param in ctor.Signature.Parameters)
                    {
                        var propName = param.Name.ToIdentifierName();
                        if (ShouldIncludeCustomParameter(param, propName, knownProps))
                        {
                            properties.Add(new PropertyProvider(
                                null,
                                MethodSignatureModifiers.Public,
                                param.Type.WithNullable(true),
                                propName,
                                new AutoPropertyBody(true),
                                this));
                            knownProps.Add(propName);
                        }
                    }
                }
            }

            var clientOptions = _clientProvider.EffectiveClientOptions;
            if (clientOptions != null)
            {
                properties.Add(new PropertyProvider(
                    null,
                    MethodSignatureModifiers.Public,
                    clientOptions.Type.WithNullable(true),
                    "Options",
                    new AutoPropertyBody(true),
                    this));
            }

            return [.. properties];
        }

        protected override MethodProvider[] BuildMethods()
        {
            var sectionParam = new ParameterProvider("section", $"The configuration section.", IConfigurationSectionType);
            var body = new List<MethodBodyStatement>();

            if (EndpointProperty != null)
            {
                AppendBindingForProperty(body, sectionParam, GetSettingPropertyName(EndpointProperty.Name), EndpointProperty.Name.ToVariableName(), EndpointProperty.Type,
                    fallbackConfigKey: EndpointProperty.Name, suppressions: EndpointProperty.Suppressions);
            }

            foreach (var param in OtherRequiredParams)
            {
                var propName = GetSettingPropertyName(param);
                var input = param.InputParameter ?? throw new InvalidOperationException("A client parameter requires input identity.");
                AppendBindingForProperty(body, sectionParam, propName, param.Name.ToVariableName(), param.Type,
                    fallbackConfigKey: input.Name.ToIdentifierName(), suppressions: ExperimentalApiHelpers.GetReferenceSuppressions(input.Type));
            }

            // Bind custom constructor parameters from custom code.
            // Only consider public constructors — internal/private constructors contain infrastructure
            // parameters (pipeline, key credentials, etc.) that are not suitable for configuration binding.
            var customConstructors = _clientProvider.CustomCodeView?.Constructors;
            if (customConstructors != null)
            {
                var knownProps = new HashSet<string>();
                if (EndpointProperty != null)
                {
                    knownProps.Add(EndpointProperty.Name);
                }
                foreach (var param in OtherRequiredParams)
                {
                    knownProps.Add(GetSettingPropertyName(param));
                }
                knownProps.Add("Credential");
                knownProps.Add("Options");
                foreach (var ctor in customConstructors)
                {
                    if (!ctor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) ||
                        HasSettingsParameter(ctor))
                    {
                        continue;
                    }

                    foreach (var param in ctor.Signature.Parameters)
                    {
                        var propName = param.Name.ToIdentifierName();
                        if (ShouldIncludeCustomParameter(param, propName, knownProps))
                        {
                            AppendBindingForProperty(body, sectionParam, GetSettingPropertyName(propName), param.Name.ToVariableName(), param.Type,
                                fallbackConfigKey: propName);
                            knownProps.Add(propName);
                        }
                    }
                }
            }

            var clientOptions = _clientProvider.EffectiveClientOptions;
            if (clientOptions != null)
            {
                AppendComplexObjectBinding(body, sectionParam, GetSettingPropertyName("Options"), "options", clientOptions.Type, fallbackConfigKey: "Options");
            }

            var bindCoreMethod = new MethodProvider(
                new MethodSignature(
                    "BindCore",
                    $"Binds configuration values from the given section.",
                    MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override,
                    null,
                    null,
                    [sectionParam]),
                new MethodBodyStatements([.. body]),
                this);

            return [bindCoreMethod];
        }

        /// <summary>
        /// Resolves the effective settings property name, honoring custom code replacements
        /// (e.g., a property renamed via <c>[CodeGenMember("OriginalName")]</c>). The effective name
        /// is used both as the property to assign during binding and as the configuration key.
        /// </summary>
        internal string GetSettingPropertyName(string generatedName)
        {
            foreach (var property in CanonicalView.Properties)
            {
                if (property.OriginalName == generatedName)
                {
                    return property.Name;
                }
            }

            return generatedName;
        }

        /// <summary>
        /// Dispatches to the appropriate binding method based on the property type.
        /// The configuration key is <paramref name="propName"/>. When <paramref name="fallbackConfigKey"/>
        /// is provided and differs from <paramref name="propName"/>, it is read when the primary key is not present.
        /// </summary>
        internal static void AppendBindingForProperty(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            CSharpType type,
            string? fallbackConfigKey = null,
            IReadOnlyList<SuppressionStatement>? suppressions = null)
        {
            if (suppressions is { Count: > 0 })
            {
                var statements = new List<MethodBodyStatement>();
                AppendBindingForProperty(statements, sectionParam, propName, varName, type, fallbackConfigKey);
                body.Add(ExperimentalApiHelpers.Suppress(statements, suppressions));
                return;
            }

            // Handle non-framework types (enums, complex objects)
            if (!type.IsFrameworkType)
            {
                if (type.IsEnum)
                {
                    if (type.IsStruct)
                    {
                        AppendEnumBinding(body, sectionParam, propName, varName, type, fallbackConfigKey);
                    }
                    else
                    {
                        AppendFixedEnumBinding(body, sectionParam, propName, varName, type, fallbackConfigKey);
                    }
                }
                else if (type.IsStruct && TryGetStructUnderlyingType(type) is { } underlyingType)
                {
                    // Non-enum struct with a discoverable constructor parameter type.
                    // Use the constructor's parameter type to pick the correct binding.
                    if (underlyingType.FrameworkType == typeof(string))
                    {
                        AppendEnumBinding(body, sectionParam, propName, varName, type, fallbackConfigKey);
                    }
                    else if (underlyingType.FrameworkType == typeof(int) || underlyingType.FrameworkType == typeof(long))
                    {
                        AppendTryParseBinding(body, sectionParam, propName, varName, typeof(int), fallbackConfigKey);
                    }
                    else if (underlyingType.FrameworkType == typeof(float) || underlyingType.FrameworkType == typeof(double))
                    {
                        AppendTryParseBinding(body, sectionParam, propName, varName, typeof(double), fallbackConfigKey);
                    }
                    else
                    {
                        AppendComplexObjectBinding(body, sectionParam, propName, varName, type, fallbackConfigKey);
                    }
                }
                else
                {
                    AppendComplexObjectBinding(body, sectionParam, propName, varName, type, fallbackConfigKey);
                }
                return;
            }

            // Handle collection types (string[]/List<string>)
            if (type.IsList)
            {
                AppendStringListBinding(body, sectionParam, propName, varName, type, fallbackConfigKey);
                return;
            }

            var frameworkType = type.FrameworkType;

            if (frameworkType == typeof(string))
            {
                AppendStringBinding(body, sectionParam, propName, varName, fallbackConfigKey);
            }
            else if (frameworkType == typeof(bool))
            {
                AppendTryParseBinding(body, sectionParam, propName, varName, typeof(bool), fallbackConfigKey);
            }
            else if (frameworkType == typeof(int))
            {
                AppendTryParseBinding(body, sectionParam, propName, varName, typeof(int), fallbackConfigKey);
            }
            else if (frameworkType == typeof(long))
            {
                AppendTryParseBinding(body, sectionParam, propName, varName, typeof(long), fallbackConfigKey);
            }
            else if (frameworkType == typeof(float))
            {
                AppendTryParseBinding(body, sectionParam, propName, varName, typeof(float), fallbackConfigKey);
            }
            else if (frameworkType == typeof(double))
            {
                AppendTryParseBinding(body, sectionParam, propName, varName, typeof(double), fallbackConfigKey);
            }
            else if (frameworkType == typeof(TimeSpan))
            {
                AppendTryParseBinding(body, sectionParam, propName, varName, typeof(TimeSpan), fallbackConfigKey);
            }
            else if (frameworkType == typeof(Uri))
            {
                AppendUriTryCreateBinding(body, sectionParam, propName, varName, fallbackConfigKey);
            }
            else
            {
                AppendComplexObjectBinding(body, sectionParam, propName, varName, type, fallbackConfigKey);
            }
        }

        /// <summary>
        /// Builds the expression that reads a configuration value: section[name], or
        /// section[name] ?? section[fallbackName] when a different fallback key is provided.
        /// </summary>
        private static ValueExpression GetConfigurationValue(ParameterProvider sectionParam, string configKey, string? fallbackConfigKey)
        {
            ValueExpression value = new IndexerExpression(sectionParam, Literal(configKey));
            return fallbackConfigKey is null || fallbackConfigKey == configKey
                ? value
                : value.NullCoalesce(new IndexerExpression(sectionParam, Literal(fallbackConfigKey)));
        }

        /// <summary>
        /// Declares a configuration section variable: IConfigurationSection s = section.GetSection(name);
        /// When a different fallback key is provided, also appends: if (!s.Exists()) { s = section.GetSection(fallbackName); }
        /// </summary>
        private static VariableExpression DeclareConfigurationSection(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string? fallbackConfigKey)
        {
            var section = sectionParam.As<IConfigurationSection>();
            body.Add(Declare((propName + "Section").ToVariableName(), IConfigurationSectionType, section.GetSection(propName), out var sectionVar));

            if (fallbackConfigKey is not null && fallbackConfigKey != propName)
            {
                var ifNotExistsStatement = new IfStatement(Not(sectionVar.As<IConfigurationSection>().Exists()));
                ifNotExistsStatement.Add(sectionVar.Assign(section.GetSection(fallbackConfigKey)).Terminate());
                body.Add(ifNotExistsStatement);
            }

            return sectionVar;
        }

        /// <summary>
        /// Appends a string binding: string? val = section[name]; if (!string.IsNullOrEmpty(val)) PropName = val;
        /// </summary>
        internal static void AppendStringBinding(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            string? fallbackConfigKey = null)
        {
            body.Add(Declare(varName, new CSharpType(typeof(string), isNullable: true), GetConfigurationValue(sectionParam, propName, fallbackConfigKey), out var valVar));
            var ifStatement = new IfStatement(Not(StringSnippets.IsNullOrEmpty(valVar.As<string>())));
            ifStatement.Add(This.Property(propName).Assign(valVar).Terminate());
            body.Add(ifStatement);
        }

        /// <summary>
        /// Appends a TryParse-based binding statement: if (Type.TryParse(section[name], out Type val)) PropName = val;
        /// </summary>
        internal static void AppendTryParseBinding(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            Type parseType,
            string? fallbackConfigKey = null)
        {
            var outDecl = new DeclarationExpression(parseType, varName, out var parsedVar, isOut: true);
            var ifStatement = new IfStatement(Static(parseType).Invoke("TryParse",
                new ValueExpression[]
                {
                    GetConfigurationValue(sectionParam, propName, fallbackConfigKey),
                    outDecl
                }));
            ifStatement.Add(This.Property(propName).Assign(parsedVar).Terminate());
            body.Add(ifStatement);
        }

        /// <summary>
        /// Appends a Uri.TryCreate binding: if (Uri.TryCreate(section[name], UriKind.Absolute, out Uri val)) PropName = val;
        /// </summary>
        internal static void AppendUriTryCreateBinding(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            string? fallbackConfigKey = null)
        {
            var outUriDecl = new DeclarationExpression(typeof(Uri), varName, out var uriVar, isOut: true);
            var ifStatement = new IfStatement(Static(typeof(Uri)).Invoke("TryCreate",
                new ValueExpression[]
                {
                    GetConfigurationValue(sectionParam, propName, fallbackConfigKey),
                    new MemberExpression(typeof(UriKind), nameof(UriKind.Absolute)),
                    outUriDecl
                }));
            ifStatement.Add(This.Property(propName).Assign(uriVar).Terminate());
            body.Add(ifStatement);
        }

        /// <summary>
        /// Appends a string list binding: IConfigurationSection s = section.GetSection(name);
        /// if (s.Exists()) { PropName = s.GetChildren().Where(c => c.Value is not null).Select(c => c.Value!).ToList(); }
        /// </summary>
        internal static void AppendStringListBinding(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            CSharpType type,
            string? fallbackConfigKey = null)
        {
            // Only handle List<string> for now
            if (type.Arguments.Count == 0 ||
                !type.Arguments[0].IsFrameworkType ||
                type.Arguments[0].FrameworkType != typeof(string))
            {
                return;
            }

            // IConfigurationSection listSection = section.GetSection("PropName");
            var sectionVar = DeclareConfigurationSection(body, sectionParam, propName, fallbackConfigKey);

            // if (listSection.Exists())
            var ifExistsStatement = new IfStatement(sectionVar.As<IConfigurationSection>().Exists());

            // listSection.GetChildren().Where(c => c.Value is not null).Select(c => c.Value!).ToList()
            var cWhereVar = new VariableExpression(IConfigurationSectionType, "c");
            var whereCondition = cWhereVar.As<IConfigurationSection>().Value().IsNot(Null);
            var whereLambda = new FuncExpression([cWhereVar.Declaration], whereCondition);
            var whereResult = sectionVar.As<IConfigurationSection>().GetChildren()
                .Invoke("Where", [whereLambda], null, false, extensionType: typeof(Enumerable));

            var cSelectVar = new VariableExpression(IConfigurationSectionType, "c");
            var selectBody = new UnaryOperatorExpression("!", cSelectVar.As<IConfigurationSection>().Value(), true);
            var selectLambda = new FuncExpression([cSelectVar.Declaration], selectBody);
            var selectResult = whereResult
                .Invoke("Select", [selectLambda], null, false, extensionType: typeof(Enumerable));

            var toListResult = selectResult.ToList();

            ifExistsStatement.Add(This.Property(propName).Assign(toListResult).Terminate());
            body.Add(ifExistsStatement);
        }

        /// <summary>
        /// Appends an extensible enum binding: if (section[name] is string val) { PropName = new TypeName(val); }
        /// </summary>
        internal static void AppendEnumBinding(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            CSharpType type,
            string? fallbackConfigKey = null)
        {
            var decl = Declare(varName, new CSharpType(typeof(string)), out var declVar);
            var ifStatement = new IfStatement(GetConfigurationValue(sectionParam, propName, fallbackConfigKey).Is(decl));
            ifStatement.Add(This.Property(propName).Assign(New.Instance(type, declVar)).Terminate());
            body.Add(ifStatement);
        }

        /// <summary>
        /// Appends a fixed enum binding: if (Enum.TryParse(section[name], out TypeName val)) { PropName = val; }
        /// </summary>
        internal static void AppendFixedEnumBinding(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            CSharpType type,
            string? fallbackConfigKey = null)
        {
            var outDecl = new DeclarationExpression(type, varName, out var parsedVar, isOut: true);
            var ifStatement = new IfStatement(Static(typeof(Enum)).Invoke("TryParse",
                new ValueExpression[]
                {
                    GetConfigurationValue(sectionParam, propName, fallbackConfigKey),
                    outDecl
                }));
            ifStatement.Add(This.Property(propName).Assign(parsedVar).Terminate());
            body.Add(ifStatement);
        }

        /// <summary>
        /// Appends a complex object binding: IConfigurationSection s = section.GetSection(name);
        /// if (s.Exists()) { PropName = new TypeName(s); }
        /// </summary>
        internal static void AppendComplexObjectBinding(
            List<MethodBodyStatement> body,
            ParameterProvider sectionParam,
            string propName,
            string varName,
            CSharpType type,
            string? fallbackConfigKey = null)
        {
            // IConfigurationSection {name}Section = section.GetSection("PropName");
            var sectionVar = DeclareConfigurationSection(body, sectionParam, propName, fallbackConfigKey);

            // if ({name}Section.Exists()) { PropName = new TypeName({name}Section); }
            var ifExistsStatement = new IfStatement(sectionVar.As<IConfigurationSection>().Exists());
            ifExistsStatement.Add(This.Property(propName).Assign(New.Instance(type, sectionVar)).Terminate());
            body.Add(ifExistsStatement);
        }

        /// <summary>
        /// Finds the single-value constructor parameter type for a non-framework struct type
        /// by looking up the type's constructors in custom code. Returns null if no suitable
        /// constructor is found.
        /// </summary>
        internal static CSharpType? TryGetStructUnderlyingType(CSharpType type)
        {
            var typeProvider = CodeModelGenerator.Instance.SourceInputModel
                .FindForTypeInCurrentCompilation(type.Namespace, type.Name);

            if (typeProvider == null)
            {
                return null;
            }

            foreach (var ctor in typeProvider.Constructors)
            {
                var parameters = ctor.Signature.Parameters;
                if (parameters.Count == 1 && parameters[0].Type.IsFrameworkType)
                {
                    return parameters[0].Type;
                }
            }

            return null;
        }

        /// <summary>
        /// Checks if a type is a standard client parameter type that should not be included as a
        /// custom settings property (credential types, endpoint types, or options types).
        /// </summary>
        internal static bool IsStandardParameterType(CSharpType type)
        {
            var effectiveType = type.IsNullable ? type.WithNullable(false) : type;

            // Skip endpoint types (Uri)
            if (effectiveType.IsFrameworkType && effectiveType.FrameworkType == typeof(Uri))
            {
                return true;
            }

            // Skip credential types — compare by both type equality and name since the CSharpType
            // from CustomCodeView (Roslyn-based) may not directly equal typeof()-based CSharpType.
            var tokenCredentialType = ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.TokenCredentialType;
            if (tokenCredentialType != null)
            {
                var currentType = effectiveType;
                while (currentType != null)
                {
                    if (currentType.Equals(tokenCredentialType) ||
                    currentType.Name == tokenCredentialType.Name)
                    {
                        return true;
                    }
                    currentType = currentType.BaseType;
                }
            }

            // Skip options types (derives from ClientPipelineOptions)
            var optionsType = ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsType;
            if (effectiveType.Equals(optionsType) || effectiveType.Name == optionsType.Name)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Checks if a custom constructor parameter can be populated from configuration.
        /// </summary>
        internal static bool IsBindableCustomParameterType(CSharpType type)
        {
            var effectiveType = type.IsNullable ? type.WithNullable(false) : type;

            if (!effectiveType.IsFrameworkType)
            {
                if (effectiveType.IsEnum)
                {
                    return true;
                }

                if (effectiveType.IsStruct)
                {
                    var underlyingType = TryGetStructUnderlyingType(effectiveType);
                    if (underlyingType == null || !underlyingType.IsFrameworkType)
                    {
                        return false;
                    }

                    var underlyingFrameworkType = underlyingType.FrameworkType;
                    return underlyingFrameworkType == typeof(string) ||
                        underlyingFrameworkType == typeof(int) ||
                        underlyingFrameworkType == typeof(long) ||
                        underlyingFrameworkType == typeof(float) ||
                        underlyingFrameworkType == typeof(double);
                }

                var typeProvider = CodeModelGenerator.Instance.SourceInputModel
                    .FindForTypeInCurrentCompilation(effectiveType.Namespace, effectiveType.Name);
                return typeProvider?.Constructors.Any(ctor =>
                    ctor.Signature.Parameters.Count == 1 &&
                    ctor.Signature.Parameters[0].Type.Name == IConfigurationSectionType.Name &&
                    ctor.Signature.Parameters[0].Type.Namespace == IConfigurationSectionType.Namespace) == true;
            }

            if (effectiveType.IsList)
            {
                return effectiveType.Arguments.Count > 0 &&
                    effectiveType.Arguments[0].IsFrameworkType &&
                    effectiveType.Arguments[0].FrameworkType == typeof(string);
            }

            var frameworkType = effectiveType.FrameworkType;
            return frameworkType == typeof(string) ||
                frameworkType == typeof(bool) ||
                frameworkType == typeof(int) ||
                frameworkType == typeof(long) ||
                frameworkType == typeof(float) ||
                frameworkType == typeof(double) ||
                frameworkType == typeof(TimeSpan) ||
                frameworkType == typeof(Uri);
        }

        private bool ShouldIncludeCustomParameter(
            ParameterProvider parameter,
            string propertyName,
            HashSet<string> knownProperties)
        {
            if (knownProperties.Contains(propertyName) || IsStandardParameterType(parameter.Type))
            {
                return false;
            }

            if (IsBindableCustomParameterType(parameter.Type))
            {
                return true;
            }

            if (_reportedUnsupportedCustomParameters.Add(propertyName))
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.UnsupportedClientSettingsParameter,
                    $"Client settings for '{_clientProvider.Name}' omitted custom constructor parameter '{parameter.Name}' of type '{parameter.Type.Name}' because it cannot be bound from configuration. Construct the client directly or use a configuration-bindable parameter type.");
            }

            return false;
        }

        /// <summary>
        /// Returns true if the constructor has a parameter whose type matches this client's
        /// settings type.
        /// </summary>
        internal bool HasSettingsParameter(ConstructorProvider ctor)
        {
            return ctor.Signature.Parameters.Any(p => p.Type.Name == Type.Name);
        }
    }
}
