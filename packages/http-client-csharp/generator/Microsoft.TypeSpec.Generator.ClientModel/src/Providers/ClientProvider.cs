// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.TypeSpec.Generator.ClientModel.Primitives;
using Microsoft.TypeSpec.Generator.ClientModel.Utilities;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.SourceInput;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    public class ClientProvider : TypeProvider
    {
        protected override bool IsClientProvider => true;

        private record AuthFields(FieldProvider AuthField);
        private record ApiKeyFields(FieldProvider AuthField, FieldProvider AuthorizationHeaderField, FieldProvider? AuthorizationApiKeyPrefixField) : AuthFields(AuthField);
        private record OAuth2Fields(FieldProvider AuthField, FieldProvider AuthorizationScopesField) : AuthFields(AuthField);
        private record ApiVersionFields(FieldProvider Field, PropertyProvider? CorrespondingOptionsProperty, string? ServiceNamespace);

        private const string AuthorizationHeaderConstName = "AuthorizationHeader";
        private const string AuthorizationApiKeyPrefixConstName = "AuthorizationApiKeyPrefix";
        private const string ApiKeyCredentialFieldName = "_keyCredential";
        private const string TokenCredentialScopesFieldName = "AuthorizationScopes";
        private const string TokenCredentialFlowsFieldName = "_flows";
        private const string TokenProviderFieldName = "_tokenProvider";
        private const string TokenCredentialFieldName = "_tokenCredential";
        private const string EndpointFieldName = "_endpoint";
        private const string CredentialParamName = "credential";
        private const string SettingsParamName = "settings";
        private const string ClientSuffix = "Client";
        private FormattableString PublicCtorDescription => $"Initializes a new instance of {Name}.";
        private readonly InputClient _inputClient;
        internal InputClient InputClient => _inputClient;
        protected override IReadOnlyList<MethodBodyStatement> BuildAttributes()
            => CustomCodeView?.Attributes.Any(ExperimentalApiHelpers.IsExperimentalAttribute) == true
                ? []
                : ExperimentalApiHelpers.BuildAttributes(_inputClient.Experimental);

        protected override SuppressionStatement[] BuildDisabledFileWarnings()
            => ExperimentalApiHelpers.GetDependencySuppressions(_inputClient.Experimental);

        private readonly InputAuth? _inputAuth;
        private readonly ParameterProvider _endpointParameter;
        private readonly ParameterProvider _subClientEndpointParameter;
        /// <summary>
        /// This field is not one of the fields in this client, but the field in my parent client to get myself.
        /// </summary>
        private readonly FieldProvider? _clientCachingField;
        private ScmMethodProvider? _clientFactoryMethod;

        private readonly ApiKeyFields? _apiKeyAuthFields;
        private readonly OAuth2Fields? _oauth2Fields;

        private IReadOnlyList<ApiVersionFields>? _apiVersionFields;
        private readonly Lazy<IReadOnlyList<ParameterProvider>> _subClientInternalConstructorParams;
        private readonly Lazy<IReadOnlyList<ClientProvider>> _subClients;
        private RestClientProvider? _restClient;
        private ClientCollectionsProvider? _collectionResultProviders;
        private readonly IReadOnlyList<InputParameter> _allClientParameters;
        private readonly Lazy<IReadOnlyList<FieldProvider>> _additionalClientFields;
        private Dictionary<string, HashSet<InputParameter>>? _clientParameterNameOwners;
        private readonly Dictionary<(bool Options, bool Public), Dictionary<string, HashSet<InputParameter>>> _clientPropertyNameOwners = [];

        private Dictionary<InputOperation, ScmMethodProviderCollection>? _methodCache;
        private Dictionary<InputOperation, ScmMethodProviderCollection> MethodCache => _methodCache ??= [];
        private TypeProvider? _backCompatProvider;

        /// <summary>
        /// Gets the effective type provider to use for backward compatibility checks.
        /// When a <see cref="_backCompatProvider"/> is set, it is used instead of this client.
        /// </summary>
        internal TypeProvider BackCompatProvider => _backCompatProvider ?? this;

        private ParameterProvider? _clientOptionsParameter;
        public ParameterProvider? ClientOptionsParameter
            => ClientOptions is null ? null : _clientOptionsParameter ??= ScmKnownParameters.ClientOptions(ClientOptions.Type);

        protected override FormattableString BuildDescription()
        {
            var description = DocHelpers.GetFormattableDescription(_inputClient.Summary, _inputClient.Doc);
            if (description != null)
            {
                return description;
            }

            if (_inputClient.Parent is null)
            {
                // Clients will always have the Client suffix appended.
                return $"The {Name}.";
            }

            return $"The {Name} sub-client.";
        }

        // for mocking
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
        protected ClientProvider()
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
        {
        }

        public ClientProvider(InputClient inputClient)
        {
            _inputClient = inputClient;
            IsMultiServiceClient = _inputClient.IsMultiServiceClient;
            CleanOperationNames(inputClient);

            // Reported here because the client is created once, while its methods can be rebuilt.
            foreach (var serviceMethod in inputClient.Methods)
            {
                RestClientProvider.ReportOptionalBagsWithRequiredParameters(serviceMethod);
            }

            _inputAuth = ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Auth;
            _endpointParameter = BuildClientEndpointParameter();
            _subClientEndpointParameter = BuildSubClientEndpointParameter();
            ClientOptions = _inputClient.Parent is null ? ClientOptionsProvider.CreateClientOptionsProvider(_inputClient, this) : null;
            bool isIndividuallyInitialized = (_inputClient.InitializedBy & InputClientInitializedBy.Individually) != 0;
            ClientSettings = isIndividuallyInitialized
                && DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public)
                ? new ClientSettingsProvider(_inputClient, this)
                : null;
            var apiKey = _inputAuth?.ApiKey;
            var keyCredentialType = ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.KeyCredentialType;
            if (apiKey != null && keyCredentialType != null)
            {
                var apiKeyAuthField = new FieldProvider(
                    FieldModifiers.Private | FieldModifiers.ReadOnly,
                    keyCredentialType,
                    ApiKeyCredentialFieldName,
                    this,
                    description: $"A credential used to authenticate to the service.");
                var authorizationHeaderField = new FieldProvider(
                    FieldModifiers.Private | FieldModifiers.Const,
                    typeof(string),
                    AuthorizationHeaderConstName,
                    this,
                    initializationValue: Literal(apiKey.Name));
                var authorizationApiKeyPrefixField = apiKey.Prefix != null ?
                    new FieldProvider(
                        FieldModifiers.Private | FieldModifiers.Const,
                        typeof(string),
                        AuthorizationApiKeyPrefixConstName,
                        this,
                        initializationValue: Literal(apiKey.Prefix)) :
                    null;
                _apiKeyAuthFields = isIndividuallyInitialized ? new(apiKeyAuthField, authorizationHeaderField, authorizationApiKeyPrefixField) : null;
            }

            var tokenAuth = _inputAuth?.OAuth2;
            var tokenCredentialType = ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.TokenCredentialType;
            if (tokenAuth != null && tokenCredentialType != null)
            {
                string tokenCredentialFieldName = TokenCredentialFieldName;
                FormattableString tokenCredentialDescription = $"A credential used to authenticate to the service.";
                if (tokenCredentialType.Equals(ClientPipelineProvider.Instance.TokenCredentialType))
                {
                    tokenCredentialFieldName = TokenProviderFieldName;
                    tokenCredentialDescription = $"A credential provider used to authenticate to the service.";
                }

                var tokenCredentialField = new FieldProvider(
                    FieldModifiers.Private | FieldModifiers.ReadOnly,
                    tokenCredentialType,
                    tokenCredentialFieldName,
                    this,
                    description: tokenCredentialDescription);

                var tokenCredentialScopesField = BuildTokenCredentialScopesField(tokenAuth, tokenCredentialType);

                _oauth2Fields = isIndividuallyInitialized ? new(tokenCredentialField, tokenCredentialScopesField) : null;
            }
            EndpointField = new(
                FieldModifiers.Private | FieldModifiers.ReadOnly,
                typeof(Uri),
                EndpointFieldName,
                this);
            PipelineProperty = new(
                description: $"The HTTP pipeline for sending and receiving REST requests and responses.",
                modifiers: MethodSignatureModifiers.Public,
                type: ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineType,
                name: "Pipeline",
                body: new AutoPropertyBody(false),
                enclosingType: this);

            // Only create the caching field if the subclient can be initialized by parent
            // (InitializedBy is Default meaning default behavior = Parent, or explicitly includes Parent)
            _canBeInitializedByParent = CanBeInitializedByParent(_inputClient);

            if (_canBeInitializedByParent)
            {
                // _clientCachingField will only have subClients (children)
                // The sub-client caching field for the sub-client which is used for building the caching fields within a parent.
                _clientCachingField = new FieldProvider(
                    FieldModifiers.Private,
                    Type,
                    $"_cached{Name}",
                    this);
            }

            _endpointParameterName = new(GetEndpointParameterName);
            _additionalClientFields = new(BuildAdditionalClientFields);
            _subClientInternalConstructorParams = new(GetSubClientInternalConstructorParameters);
            _clientParameters = new(GetClientParameters);
            _effectiveClientParamNames = new(() => GetEffectiveParameterNames(_inputClient.Parameters));
            _subClients = new(GetSubClients);
            _allClientParameters = GetAllClientParameters();
        }

        private void CleanOperationNames(InputClient inputClient)
        {
            var projectedNames = inputClient.Methods.Select(serviceMethod => (
                ServiceMethod: serviceMethod,
                OriginalName: GetOperationName(serviceMethod, normalizePublicName: false),
                UpdatedName: GetOperationName(serviceMethod))).ToArray();
            var selectedNames = new Dictionary<InputServiceMethod, string>();

            foreach (var projectedName in projectedNames)
            {
                var updatedOperationName = projectedName.UpdatedName;
                var correctionConsidered = updatedOperationName != projectedName.OriginalName ||
                    HasPublicOperation(projectedName.ServiceMethod) &&
                    projectedName.OriginalName.NormalizeCSharpUrlSuffix().NormalizeCSharpAcronyms() != projectedName.OriginalName;
                if (!projectedName.ServiceMethod.IsExactName && correctionConsidered &&
                    HasConflict(updatedOperationName))
                {
                    updatedOperationName = projectedName.OriginalName.NormalizeCSharpUrlSuffix().NormalizeLegacyCSharpAcronyms();
                    if (HasConflict(updatedOperationName))
                    {
                        updatedOperationName = projectedName.OriginalName;
                    }
                    for (int suffix = 1; HasConflict(updatedOperationName); suffix++)
                    {
                        updatedOperationName = $"{projectedName.OriginalName}{suffix}";
                    }
                }

                selectedNames.Add(projectedName.ServiceMethod, updatedOperationName);
                projectedName.ServiceMethod.Update(name: updatedOperationName);
                projectedName.ServiceMethod.Operation.Update(name: updatedOperationName);

                bool HasConflict(string name) => IsClaimedByDeclarationMember(name) || projectedNames.Any(other =>
                    !ReferenceEquals(other.ServiceMethod, projectedName.ServiceMethod) &&
                    other.OriginalName != projectedName.OriginalName &&
                    (OperationNamesCollide(other.UpdatedName, name) ||
                     OperationNamesCollide(selectedNames.GetValueOrDefault(other.ServiceMethod, other.UpdatedName), name) ||
                     OperationNamesCollide(other.OriginalName, name)));
            }
        }

        private static bool OperationNamesCollide(string firstName, string secondName)
            => firstName == secondName || firstName == $"{secondName}Async" || $"{firstName}Async" == secondName;

        internal bool HasPublicOperation(InputServiceMethod method) => method.Accessibility == "public" &&
            (method.Operation.GenerateProtocolMethod || method.Operation.GenerateConvenienceMethod) &&
            MethodSignatureHelper.IsPublicApi(BackCompatProvider.DeclarationModifiers);

        private bool IsClaimedByDeclarationMember(string name)
        {
            var owner = BackCompatProvider;
            var asyncName = name + "Async";
            return owner.Name == name || owner.Name == asyncName ||
                owner.CustomCodeView?.Properties.Any(property => property.ExplicitInterface is null &&
                    (property.Name == name || property.Name == asyncName)) == true ||
                owner.CustomCodeView?.Fields.Any(field => field.Name == name || field.Name == asyncName) == true ||
                _inputClient.Children.Where(CanBeInitializedByParent).Any(child =>
                {
                    var factory = ScmCodeModelGenerator.Instance.TypeFactory;
                    var childName = factory.ClientNames.TryGetValue(child, out var allocatedName)
                        ? allocatedName : GetClientNameCandidate(child).Name;
                    var childNamespace = string.IsNullOrEmpty(child.Namespace) ? factory.PrimaryNamespace : factory.GetCleanNameSpace(child.Namespace);
                    var customChild = ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(childNamespace, childName);
                    var accessorName = GetClientAccessorName(customChild?.Name ?? childName);
                    return accessorName == name || accessorName == asyncName;
                });
        }

        private string GetOperationName(InputServiceMethod serviceMethod, bool normalizePublicName = true)
        {
            if (serviceMethod.IsExactName)
            {
                return serviceMethod.Operation.Name;
            }

            var originalName = (serviceMethod.Operation.OriginalName ?? serviceMethod.Operation.Name).ToIdentifierName();
            var operationName = TryNormalizeListOperationName(serviceMethod, originalName, out var listNormalizedName)
                ? listNormalizedName
                : originalName;

            if (!normalizePublicName)
            {
                return operationName;
            }

            return ProjectPublicName(serviceMethod, operationName);
        }

        private string ProjectPublicName(InputServiceMethod serviceMethod, string operationName)
        {
            if (serviceMethod.IsExactName)
            {
                return operationName;
            }

            var urlNormalizedName = operationName.NormalizeCSharpUrlSuffix();
            var normalizedName = HasPublicOperation(serviceMethod)
                ? urlNormalizedName.NormalizeCSharpAcronyms()
                : urlNormalizedName.NormalizeLegacyCSharpAcronyms();
            if (normalizedName == operationName)
            {
                return operationName;
            }

            if (HasExistingName(operationName))
            {
                return operationName;
            }

            // Previous generators may already have normalized Url to Uri without normalizing acronyms.
            if (urlNormalizedName != operationName && HasExistingName(urlNormalizedName))
            {
                return urlNormalizedName;
            }

            var legacyName = urlNormalizedName.NormalizeLegacyCSharpAcronyms();
            if (legacyName != operationName && HasExistingName(legacyName))
            {
                return legacyName;
            }

            if (normalizedName != urlNormalizedName)
            {
                if (IsClaimedByDeclarationMember(normalizedName))
                {
                    return urlNormalizedName;
                }
            }

            return normalizedName;
        }

        private bool TryNormalizeListOperationName(
            InputServiceMethod serviceMethod,
            string originalName,
            out string normalizedName,
            bool checkPublicCollisions = true)
        {
            normalizedName = NormalizeName(originalName);
            if (normalizedName == originalName)
            {
                return false;
            }

            // Keep distinct input operations distinct before public names and request builders are projected.
            foreach (var other in _inputClient.Methods)
            {
                if (ReferenceEquals(serviceMethod, other))
                {
                    continue;
                }

                var otherInputName = other.IsExactName
                    ? other.Operation.Name
                    : (other.Operation.OriginalName ?? other.Operation.Name).ToIdentifierName();
                if (otherInputName == originalName)
                {
                    continue;
                }

                var candidateRestName = normalizedName.ToIdentifierName();
                var otherRestName = (other.IsExactName ? otherInputName.ToIdentifierName() : NormalizeName(otherInputName)).ToIdentifierName();
                var candidateBuilderNames = GetRestRequestBuilderNames(serviceMethod, candidateRestName);
                var otherBuilderNames = GetRestRequestBuilderNames(other, otherRestName);
                if (candidateBuilderNames.Intersect(otherBuilderNames, StringComparer.Ordinal).Any())
                {
                    return false;
                }

                if (!checkPublicCollisions)
                {
                    continue;
                }

                var otherName = other.IsExactName ? other.Operation.Name : NormalizeName(otherInputName);
                var candidatePublicNames = GetProtocolMethodNames(serviceMethod, ProjectPublicName(serviceMethod, normalizedName));
                var otherPublicNames = GetProtocolMethodNames(other, ProjectPublicName(other, otherName));
                var candidateNamesBeforeProjection = GetProtocolMethodNames(serviceMethod, normalizedName);
                var otherNamesBeforeProjection = GetProtocolMethodNames(other, otherName);
                if (candidatePublicNames.Intersect(otherPublicNames, StringComparer.Ordinal).Any() &&
                    candidateNamesBeforeProjection.Intersect(otherNamesBeforeProjection, StringComparer.Ordinal).Any())
                {
                    return false;
                }
            }

            return true;
        }

        private static string[] GetRestRequestBuilderNames(InputServiceMethod serviceMethod, string operationName)
        {
            var hasNextLink = serviceMethod is InputPagingServiceMethod { PagingMetadata.NextLink: not null };
            var names = new string[hasNextLink ? 2 : 1];
            names[0] = $"Create{operationName}Request";
            if (hasNextLink)
            {
                names[1] = $"CreateNext{operationName}Request";
            }

            return names;
        }

        private static string[] GetProtocolMethodNames(InputServiceMethod method, string operationName)
        {
            bool hasStreamingResponse = method.Operation.Responses
                .FirstOrDefault(response => !response.IsErrorResponse)?.BodyType is InputStreamingType;
            return hasStreamingResponse
                ? [$"{operationName}Async"]
                : [operationName, $"{operationName}Async"];
        }

        internal static IEnumerable<string> GetReservedOperationNames(InputClient client)
        {
            // Type allocation must reserve operation aliases without constructing a client and reentering that allocation.
            foreach (var method in client.Methods)
            {
                var originalName = method.IsExactName
                    ? method.Operation.Name
                    : (method.Operation.OriginalName ?? method.Operation.Name).ToIdentifierName();
                var names = method.IsExactName ? new[] { originalName } : new[] { originalName, NormalizeName(originalName) };
                foreach (var name in names)
                {
                    var urlName = method.IsExactName ? name : name.NormalizeCSharpUrlSuffix();
                    var projectedName = !method.IsExactName && method.Accessibility == "public" &&
                        (method.Operation.GenerateProtocolMethod || method.Operation.GenerateConvenienceMethod)
                        ? urlName.NormalizeCSharpAcronyms()
                        : urlName;
                    var legacyName = method.IsExactName ? name : urlName.NormalizeLegacyCSharpAcronyms();
                    foreach (var candidate in new[] { name, urlName, projectedName, legacyName }.Distinct())
                    {
                        foreach (var methodName in GetProtocolMethodNames(method, candidate))
                        {
                            yield return methodName;
                        }
                    }
                }
            }
        }

        private static string NormalizeName(string operationName)
        {
            // Replace List with Get as .NET convention is to use Get for list operations.
            if (operationName == "List")
            {
                return "GetAll";
            }
            if (operationName.StartsWith("List", StringComparison.Ordinal) &&
                operationName.Length > 4 && char.IsUpper(operationName[4]))
            {
                return $"Get{operationName.Substring(4)}";
            }

            return operationName;
        }

        private bool HasExistingName(string name)
        {
            var asyncName = $"{name}Async";
            var lastContractMethods = BackCompatProvider.LastContractView?.Methods ?? LastContractView?.Methods;
            foreach (var method in lastContractMethods ?? [])
            {
                if (MethodSignatureHelper.IsPublicApi(method.Signature.Modifiers) &&
                    (method.Signature.Name == name || method.Signature.Name == asyncName))
                {
                    return true;
                }
            }

            var customMethods = BackCompatProvider.CustomCodeView?.Methods ?? CustomCodeView?.Methods;
            foreach (var method in customMethods ?? [])
            {
                if (method.Signature.Name == name || method.Signature.Name == asyncName)
                {
                    return true;
                }
            }

            return false;
        }

        internal string GetRestOperationName(InputServiceMethod serviceMethod)
        {
            // Request builders use the stable input operation identity rather than the mutable public method name.
            // Preserve the original acronym casing and Url suffix so projections honoring previous GA names
            // and newer projections with normalized public names continue to reference the same request builder.
            if (serviceMethod.IsExactName)
            {
                return serviceMethod.Operation.Name.ToIdentifierName();
            }

            var originalName = (serviceMethod.Operation.OriginalName ?? serviceMethod.Operation.Name).ToIdentifierName();
            return TryNormalizeListOperationName(
                serviceMethod,
                originalName,
                out var normalizedName,
                checkPublicCollisions: false)
                ? normalizedName.ToIdentifierName()
                : originalName.ToIdentifierName();
        }

        private string? _namespace;
        // This `BuildNamespace` method has been called twice - one when building the `Type`, the other is trying to find the CustomCodeView, both of them are required.
        // therefore here to avoid this being called twice because this method now reports a diagnostic, we cache the result.
        protected override string BuildNamespace() => _namespace ??= BuildNamespaceCore();

        private string BuildNamespaceCore()
        {
            // if namespace is empty, we fallback to the root namespace
            if (string.IsNullOrEmpty(_inputClient.Namespace))
            {
                return base.BuildNamespace();
            }
            var ns = ScmCodeModelGenerator.Instance.TypeFactory.GetCleanNameSpace(_inputClient.Namespace);

            // figure out if this namespace has been changed for this client
            if (!IsLastNamespaceSegmentTheSame(ns, _inputClient.Namespace))
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(DiagnosticCodes.ClientNamespaceConflict, $"namespace {_inputClient.Namespace} conflicts with client {_inputClient.Name}, please use `@clientName` to specify a different name for the client.", _inputClient.CrossLanguageDefinitionId);
            }
            return ns;
        }

        internal static (string Name, string FinalName, string Namespace, string OriginalName, bool CanRename) GetClientNameCandidate(InputClient inputClient)
        {
            // Constructing a client here can resolve parameter models and reenter the model-name index.
            var typeNamespace = string.IsNullOrEmpty(inputClient.Namespace)
                ? ScmCodeModelGenerator.Instance.TypeFactory.PrimaryNamespace
                : ScmCodeModelGenerator.Instance.TypeFactory.GetCleanNameSpace(inputClient.Namespace);
            var originalName = inputClient.IsExactName ? inputClient.Name : inputClient.Name.ToIdentifierName();
            var name = inputClient.IsExactName ? inputClient.Name : NormalizeTypeNameForNewContract(
                originalName, typeNamespace, null, static name => name.NormalizeCSharpAcronyms());
            var customType = ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(typeNamespace, name);
            return (name, customType?.Name ?? name, customType?.Type.Namespace ?? typeNamespace, originalName,
                !inputClient.IsExactName && name != originalName && name == originalName.NormalizeCSharpAcronyms());
        }

        /// <summary>
        /// Checks if two namespaces share the same last segment
        /// </summary>
        /// <param name="left">the first namespace</param>
        /// <param name="right">the second namespace</param>
        /// <returns></returns>
        internal static bool IsLastNamespaceSegmentTheSame(string left, string right)
        {
            // finish this via Span API
            var leftSpan = left.AsSpan();
            var rightSpan = right.AsSpan();
            // swap if left is longer, we ensure left is the shorter one
            if (leftSpan.Length > rightSpan.Length)
            {
                var temp = leftSpan;
                leftSpan = rightSpan;
                rightSpan = temp;
            }
            for (int i = 1; i <= leftSpan.Length; i++)
            {
                var lc = leftSpan[^i];
                var rc = rightSpan[^i];
                // check if each char is the same from the right-most side
                // if both of them are dot, we finished scanning the last segment - and if we could be here, meaning all of them are the same, return true.
                if (lc == '.' && rc == '.')
                {
                    return true;
                }
                // if these are different - there is one different character, return false.
                if (lc != rc)
                {
                    return false;
                }
            }

            // we come here because we run out of characters in left - which means left does not have a dot.
            // if they have the same length, they are identical, return true
            if (leftSpan.Length == rightSpan.Length)
            {
                return true;
            }
            // otherwise, right is longer, we check its next character, if it is the dot, return true, otherwise return false.
            return rightSpan[^(leftSpan.Length + 1)] == '.';
        }

        private IReadOnlyList<ParameterProvider> GetSubClientInternalConstructorParameters()
        {
            var subClientParameters = new List<ParameterProvider>
            {
                PipelineProperty.AsParameter
            };

            // Auth credentials are NOT included here — the parent passes its authenticated
            // pipeline, so the sub-client doesn't need separate credential parameters.
            subClientParameters.Add(_subClientEndpointParameter);
            subClientParameters.AddRange(ClientParameters);

            return subClientParameters;
        }

        /// <summary>
        /// Determines whether this subclient has non-infrastructure parameters
        /// (not API versions, not endpoint) that are not present on the parent's InputClient.Parameters.
        /// Uses the raw <see cref="InputClient.Parameters"/> to avoid circular lazy-initialization dependencies.
        /// </summary>
        internal bool HasAccessorOnlyParameters(InputClient parentInputClient)
        {
            var parentParamNames = GetEffectiveParameterNames(parentInputClient.Parameters);

            return _inputClient.Parameters
                .Where(p => !p.IsApiVersion && !(p is InputEndpointParameter ep && ep.IsEndpoint))
                .Any(p => !IsSupersededByClientParameter(p, parentParamNames));
        }

        /// <summary>
        /// Builds a set of effective parameter names. When a parameter has a ParamAlias,
        /// the alias is used instead of the parameter name.
        /// </summary>
        private static HashSet<string> GetEffectiveParameterNames(IReadOnlyList<InputParameter> parameters)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in parameters)
            {
                if (p is InputMethodParameter { ParamAlias: string alias })
                {
                    names.Add(alias);
                }
                else
                {
                    names.Add(p.Name);
                }
            }
            return names;
        }

        private Lazy<HashSet<string>> _effectiveClientParamNames;

        private Lazy<IReadOnlyList<ParameterProvider>> _clientParameters;
        internal IReadOnlyList<ParameterProvider> ClientParameters => _clientParameters.Value;
        private IReadOnlyList<ParameterProvider> GetClientParameters()
        {
            var parameters = new List<ParameterProvider>(_additionalClientFields.Value.Count);
            foreach (var field in _additionalClientFields.Value)
            {
                var input = _allClientParameters.FirstOrDefault(p =>
                    !p.IsApiVersion && field.Name == "_" + p.Name.ToVariableName());
                var fieldParameter = field.AsParameter;
                if (input is null)
                {
                    parameters.Add(fieldParameter);
                    continue;
                }
                var parameter = CreateClientParameter(input);
                if (parameter != null)
                {
                    parameters.Add(new ParameterProvider(
                        parameter.Name, parameter.Description, fieldParameter.Type,
                        field: field, wireInfo: fieldParameter.WireInfo, validation: fieldParameter.Validation,
                        location: parameter.Location, inputParameter: input));
                }
            }
            return parameters;
        }

        private Lazy<string?> _endpointParameterName;
        private InputEndpointParameter? _inputEndpointParam;
        private readonly bool _canBeInitializedByParent;
        internal string? EndpointParameterName => _endpointParameterName.Value;

        private string? GetEndpointParameterName()
        {
            foreach (var param in _inputClient.Parameters)
            {
                if (param is InputEndpointParameter endpointParameter && endpointParameter.IsEndpoint)
                {
                    //this will be the beginning of the url string so we will skip it when creating the uri builder
                    return $"{{{param.SerializedName}}}";
                }
            }
            return null;
        }

        internal bool IsMultiServiceClient { get; }

        internal FieldProvider? GetApiVersionFieldForService(string? serviceNamespace)
        {
            if (_apiVersionFields == null || _apiVersionFields.Count == 0)
            {
                return null;
            }

            if (_apiVersionFields.Count == 1 || string.IsNullOrEmpty(serviceNamespace))
            {
                return _apiVersionFields[0].Field;
            }

            return _apiVersionFields.FirstOrDefault(
                f => string.Equals(f.ServiceNamespace, serviceNamespace, StringComparison.OrdinalIgnoreCase))?.Field;
        }

        /// <summary>
        /// Gets the corresponding <see cref="RestClientProvider"/> for this client.
        /// </summary>
        public RestClientProvider RestClient => _restClient ??= new RestClientProvider(_inputClient, this);

        /// <summary>
        /// Gets the partial client declaration containing this client's nested paging helpers.
        /// </summary>
        public ClientCollectionsProvider CollectionResultProviders => _collectionResultProviders ??= new ClientCollectionsProvider(this);

        public override void Reset()
        {
            base.Reset();
            _methodCache = null;
            _restClient?.Reset();
            _collectionResultProviders?.Reset();
        }

        public ClientOptionsProvider? ClientOptions { get; }
        public ClientSettingsProvider? ClientSettings { get; }

        /// <summary>
        /// Gets the effective <see cref="ClientOptionsProvider"/> — the client's own options for root clients,
        /// or the root client's options for individually-initialized sub-clients.
        /// </summary>
        internal ClientOptionsProvider? EffectiveClientOptions => ClientOptions ?? GetRootClient()?.ClientOptions;

        public PropertyProvider PipelineProperty { get; }
        public FieldProvider EndpointField { get; }

        public IReadOnlyList<ClientProvider> SubClients => _subClients.Value;

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", $"{Name}.cs");

        protected override string BuildName()
            => ScmCodeModelGenerator.Instance.TypeFactory.ClientNames.TryGetValue(_inputClient, out var name)
                ? name
                : _inputClient.IsExactName ? _inputClient.Name : NormalizeTypeNameForNewContract(_inputClient.Name.ToIdentifierName());

        protected override string? BuildOriginalName() => _inputClient.IsExactName ? null : _inputClient.Name.ToIdentifierName();

        protected override void OnIdentityUpdated(string previousName, string previousNamespace)
        {
            base.OnIdentityUpdated(previousName, previousNamespace);
            _clientParameterNameOwners = null;
            _clientPropertyNameOwners.Clear();
            var previousOptionsType = ClientOptions?.Type.WithNullable(true);
            UpdateDependentIdentity(_restClient, string.Empty);
            UpdateDependentIdentity(ClientOptions, "Options");
            UpdateDependentIdentity(ClientSettings, "Settings");
            if (previousOptionsType != null && !CSharpType.IgnoreNullableComparer.Equals(previousOptionsType, ClientOptions!.Type))
            {
                UpdateOptionsReferences(this);
            }

            if (_clientFactoryMethod?.Signature.Name == GetClientAccessorName(previousName))
            {
                _clientFactoryMethod.Signature.Update(
                    name: GetClientAccessorName(Name),
                    description: $"Initializes a new instance of {Name}");
            }

            void UpdateDependentIdentity(TypeProvider? provider, string suffix)
            {
                // Do not rename shared options or explicitly customized dependent types.
                if (provider?.Name == $"{previousName}{suffix}" && provider.Type.Namespace == previousNamespace)
                {
                    var constructors = provider.Constructors;
                    provider.Update(name: $"{Name}{suffix}", @namespace: Type.Namespace);
                    foreach (var constructor in constructors)
                    {
                        constructor.Signature.Update(name: provider.Name);
                        var previousDescription = constructor.Signature.Description?.ToString();
                        FormattableString? description = previousDescription switch
                        {
                            var value when value == $"Initializes a new instance of {previousName}{suffix}."
                                => $"Initializes a new instance of {provider.Name}.",
                            var value when value == $"Initializes a new instance of {previousName}{suffix} from configuration."
                                => $"Initializes a new instance of {provider.Name} from configuration.",
                            _ => null
                        };
                        if (description != null)
                        {
                            constructor.Signature.Update(description: description);
                            if (constructor.XmlDocs.Summary is { Lines.Count: 1, InnerStatements.Count: 0 } summary &&
                                summary.Lines[0].ToString() == previousDescription)
                            {
                                constructor.XmlDocs.Update(summary: new XmlDocSummaryStatement([description]));
                            }
                        }
                    }
                    // Identity updates reset constructors; retain changes from earlier visitors.
                    provider.Update(constructors: constructors);
                }
            }

            void UpdateOptionsReferences(ClientProvider client)
            {
                foreach (var property in client.ClientSettings?.Properties ?? [])
                {
                    if (CSharpType.IgnoreNullableComparer.Equals(property.Type, previousOptionsType))
                    {
                        property.Update(type: ClientOptions!.Type.WithNullable(property.Type.IsNullable));
                    }
                }
                if (client._subClients.IsValueCreated)
                {
                    foreach (var subClient in client._subClients.Value)
                    {
                        UpdateOptionsReferences(subClient);
                    }
                }
            }
        }

        internal static bool CanBeInitializedByParent(InputClient client) => client.Parent != null &&
            (client.InitializedBy.HasFlag(InputClientInitializedBy.Parent) || client.InitializedBy == InputClientInitializedBy.Default);

        internal static string GetClientAccessorName(string name) => name.EndsWith(ClientSuffix, StringComparison.OrdinalIgnoreCase)
            ? $"Get{name}"
            : $"Get{name}{ClientSuffix}";

        protected override IReadOnlyList<CSharpType> BuildHelperDependencyTypes()
        {
            foreach (var method in Methods.OfType<ScmMethodProvider>())
            {
                if (method.BodyStatements != null)
                {
                    return [ScmCodeModelGenerator.Instance.ClientPipelineExtensionsDefinition.Type];
                }
            }

            return [];
        }

        protected override IReadOnlyList<CSharpType> BuildBodyDependencyTypes()
        {
            var dependencies = new List<CSharpType>();
            foreach (var method in Methods.OfType<ScmMethodProvider>())
            {
                if (method.BodyStatements == null)
                {
                    continue;
                }

                if (method.CollectionDefinition != null)
                {
                    dependencies.Add(method.CollectionDefinition.Type);
                }

                // Service method metadata can mention wire-only request/response models that are not
                // emitted in the generated method signature or body. The graph builder and structured
                // body scanner capture the generated types that are actually referenced.
            }

            return dependencies;
        }

        protected override FieldProvider[] BuildFields()
        {
            List<FieldProvider> fields = [EndpointField];

            if (_apiKeyAuthFields != null)
            {
                // No longer add AuthField (_keyCredential) — auth is handled via AuthenticationPolicy parameter in the internal constructor
                fields.Add(_apiKeyAuthFields.AuthorizationHeaderField);
                if (_apiKeyAuthFields.AuthorizationApiKeyPrefixField != null)
                {
                    fields.Add(_apiKeyAuthFields.AuthorizationApiKeyPrefixField);
                }
            }

            if (_oauth2Fields != null)
            {
                // No longer add AuthField (_tokenProvider) — auth is handled via AuthenticationPolicy parameter in the internal constructor
                fields.Add(_oauth2Fields.AuthorizationScopesField);
            }

            fields.AddRange(_additionalClientFields.Value);

            // add sub-client caching fields
            foreach (var subClient in _subClients.Value)
            {
                // Only add caching field when the accessor does not require additional parameters.
                // If the subclient has parameters that are not on the parent, each accessor call may
                // produce a different client instance, so caching is not appropriate.
                if (subClient._clientCachingField != null && !subClient.HasAccessorOnlyParameters(_inputClient))
                {
                    fields.Add(subClient._clientCachingField);
                }
            }

            return [.. fields];
        }

        private IReadOnlyList<FieldProvider> BuildAdditionalClientFields()
        {
            var fields = new List<FieldProvider>();
            bool builtApiVersionFields = false;

            foreach (var p in _allClientParameters)
            {
                if (p is not InputEndpointParameter || p is InputEndpointParameter endpointParameter && !endpointParameter.IsEndpoint)
                {
                    var type = p is { IsApiVersion: true, Type: InputEnumType enumType }
                        ? ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(enumType.ValueType)
                        : ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(p.Type);

                    if (type is null)
                    {
                        continue;
                    }

                    var wireInfo = new PropertyWireInformation(
                        ScmCodeModelGenerator.Instance.TypeFactory.GetSerializationFormat(p.Type),
                        p.IsRequired,
                        false,
                        p.Type is InputNullableType,
                        false,
                        p.SerializedName,
                        false,
                        p.IsApiVersion);

                    if (p.IsApiVersion)
                    {
                        if (!builtApiVersionFields)
                        {
                            _apiVersionFields = BuildApiVersionFields(p, type, wireInfo);
                            fields.AddRange(_apiVersionFields.Select(f => f.Field).OrderBy(f => f.Name));
                            builtApiVersionFields = true;
                        }
                    }
                    else
                    {
                        var field = new FieldProvider(
                            FieldModifiers.Private | FieldModifiers.ReadOnly,
                            type.WithNullable(!p.IsRequired),
                            "_" + p.Name.ToVariableName(),
                            this,
                            wireInfo: wireInfo);
                        field.Update(suppressions: ExperimentalApiHelpers.GetReferenceSuppressions(p.Type));
                        fields.Add(field);
                    }
                }
            }

            return fields;
        }

        private List<ApiVersionFields> BuildApiVersionFields(
            InputParameter inputParameter,
            CSharpType type,
            PropertyWireInformation wireInfo)
        {
            var fieldType = type.WithNullable(!inputParameter.IsRequired);
            string fieldName = "_" + inputParameter.Name.ToVariableName();

            if (ClientOptions?.VersionProperties is { } versionProperties)
            {
                var propertyCount = versionProperties.Count;
                var fields = new List<ApiVersionFields>(propertyCount);

                foreach (var (enumProvider, property) in versionProperties)
                {
                    var name = propertyCount > 1
                        ? "_" + property.Name.ToVariableName()
                        : fieldName;

                    var field = new FieldProvider(
                        FieldModifiers.Private | FieldModifiers.ReadOnly,
                        fieldType,
                        name,
                        this,
                        wireInfo: wireInfo);

                    fields.Add(new ApiVersionFields(field, property, enumProvider.InputNamespace));
                }

                return fields;
            }
            else
            {
                var field = new FieldProvider(
                    FieldModifiers.Private | FieldModifiers.ReadOnly,
                    fieldType,
                    fieldName,
                    this,
                    wireInfo: wireInfo);

                return [new ApiVersionFields(field, null, null)];
            }
        }

        protected override PropertyProvider[] BuildProperties()
        {
            return [PipelineProperty];
        }

        protected override ConstructorProvider[] BuildConstructors()
        {
            var mockingConstructor = ConstructorProviderHelper.BuildMockingConstructor(this);
            // handle sub-client constructors
            if (ClientOptionsParameter is null)
            {
                var constructors = new List<ConstructorProvider> { mockingConstructor };

                if (_canBeInitializedByParent)
                {
                    List<MethodBodyStatement> body = new(3) { EndpointField.Assign(_subClientEndpointParameter).Terminate() };
                    foreach (var p in _subClientInternalConstructorParams.Value)
                    {
                        var assignment = p.Field?.Assign(p).Terminate() ?? p.Property?.Assign(p).Terminate();
                        if (assignment != null)
                        {
                            body.Add(assignment);
                        }
                    }
                    var subClientConstructor = new ConstructorProvider(
                        new ConstructorSignature(Type, PublicCtorDescription, MethodSignatureModifiers.Internal, _subClientInternalConstructorParams.Value),
                        body,
                        this);
                    constructors.Add(subClientConstructor);
                }

                // Check if InitializedBy includes Individually
                bool includesIndividually = (_inputClient.InitializedBy & InputClientInitializedBy.Individually) != 0;

                if (includesIndividually)
                {
                    // Add public constructors for individual initialization
                    AppendSubClientPublicConstructors(constructors);
                }

                return [.. constructors];
            }

            // we need to construct two sets of constructors for both auth if we supported any.
            var primaryConstructors = new List<ConstructorProvider>();
            var secondaryConstructors = new List<ConstructorProvider>();

            bool hasAnyAuth = _apiKeyAuthFields != null || _oauth2Fields != null;

            // The internal implementation constructor takes AuthenticationPolicy? as first parameter.
            // It is shared across all auth types - add it once.
            if (hasAnyAuth || _apiKeyAuthFields == null && _oauth2Fields == null)
            {
                // Always add the single internal implementation constructor
                var authPolicyParam = new ParameterProvider(
                    "authenticationPolicy",
                    $"The authentication policy to use for pipeline creation.",
                    new CSharpType(typeof(AuthenticationPolicy), isNullable: true));

                var requiredNonAuthParams = GetRequiredParameters(null);
                ParameterProvider[] internalConstructorParameters = [authPolicyParam, _endpointParameter, .. requiredNonAuthParams, ClientOptionsParameter];

                // Use the first available auth fields to determine pipeline auth type
                AuthFields? firstAuthFields = _apiKeyAuthFields as AuthFields ?? _oauth2Fields;
                var internalConstructor = new ConstructorProvider(
                    new ConstructorSignature(Type, PublicCtorDescription, MethodSignatureModifiers.Internal, internalConstructorParameters),
                    BuildPrimaryConstructorBody(internalConstructorParameters, firstAuthFields, authPolicyParam, ClientOptions, ClientOptionsParameter, addExplicitValidation: true),
                    this);
                primaryConstructors.Add(internalConstructor);
            }

            // if there is key auth
            if (_apiKeyAuthFields != null)
            {
                AppendPublicConstructors(_apiKeyAuthFields, primaryConstructors, secondaryConstructors);
            }
            // if there is oauth2 auth
            if (_oauth2Fields != null)
            {
                AppendPublicConstructors(_oauth2Fields, primaryConstructors, secondaryConstructors);
            }

            bool onlyContainsUnsupportedAuth = _inputAuth != null && _apiKeyAuthFields == null && _oauth2Fields == null;
            // if there is no auth
            if (_apiKeyAuthFields == null && _oauth2Fields == null)
            {
                AppendPublicConstructors(null, primaryConstructors, secondaryConstructors, onlyContainsUnsupportedAuth);
            }

            var shouldIncludeMockingConstructor = !onlyContainsUnsupportedAuth && secondaryConstructors.All(c => c.Signature.Parameters.Count > 0);

            var settingsConstructors = BuildSettingsConstructors();

            return shouldIncludeMockingConstructor
                ? [ConstructorProviderHelper.BuildMockingConstructor(this), .. secondaryConstructors, .. primaryConstructors, .. settingsConstructors]
                : [.. secondaryConstructors, .. primaryConstructors, .. settingsConstructors];

            void AppendPublicConstructors(
                AuthFields? authFields,
                List<ConstructorProvider> primaryConstructors,
                List<ConstructorProvider> secondaryConstructors,
                bool onlyContainsUnsupportedAuth = false)
            {
                // Public constructor with credential parameter — delegates to the internal constructor.
                var requiredParameters = GetRequiredParameters(authFields?.AuthField);
                ParameterProvider[] primaryConstructorParameters = [_endpointParameter, .. requiredParameters, ClientOptionsParameter];
                var constructorModifier = onlyContainsUnsupportedAuth ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public;

                // Build the auth policy expression for the this() initializer
                ValueExpression authPolicyArg = BuildAuthPolicyArgument(authFields, requiredParameters);
                var initializerArgs = new List<ValueExpression> { authPolicyArg, _endpointParameter };
                // Add non-auth required parameters from the SAME parameter list (requiredParameters)
                // to ensure the initializer references the same objects as the constructor signature.
                string? authParamName = authFields != null
                    ? (authFields.AuthField.Name != TokenProviderFieldName ? CredentialParamName : authFields.AuthField.AsParameter.Name)
                    : null;
                foreach (var p in requiredParameters)
                {
                    if (authParamName == null || p.Name != authParamName)
                    {
                        initializerArgs.Add(p);
                    }
                }
                initializerArgs.Add(ClientOptionsParameter!);

                var primaryConstructor = new ConstructorProvider(
                    new ConstructorSignature(Type, PublicCtorDescription, constructorModifier, primaryConstructorParameters,
                        initializer: new ConstructorInitializer(false, initializerArgs)),
                    MethodBodyStatement.Empty,
                    this);
                primaryConstructors.Add(primaryConstructor);

                // If the endpoint parameter contains an initialization value, it is not required.
                ParameterProvider[] secondaryConstructorParameters = _endpointParameter.InitializationValue is null
                    ? [_endpointParameter, .. requiredParameters]
                    : [.. requiredParameters];
                var secondaryConstructor = BuildSecondaryConstructor(secondaryConstructorParameters, primaryConstructorParameters, constructorModifier);

                secondaryConstructors.Add(secondaryConstructor);

                // When endpoint has a default value and there are required parameters,
                // add an additional constructor that accepts required parameters + options.
                // This allows users to customize client options without specifying the endpoint.
                // Note: Required parameters typically include auth credentials when auth is present.
                if (_endpointParameter.InitializationValue is not null && requiredParameters.Count > 0)
                {
                    ParameterProvider[] simplifiedConstructorWithOptionsParameters = [.. requiredParameters, ClientOptionsParameter];
                    var simplifiedConstructorWithOptions = BuildSecondaryConstructor(simplifiedConstructorWithOptionsParameters, primaryConstructorParameters, constructorModifier);
                    secondaryConstructors.Add(simplifiedConstructorWithOptions);
                }
            }
        }

        private IEnumerable<ConstructorProvider> BuildSettingsConstructors()
        {
            if (ClientSettings == null || ClientSettings.EndpointProperty == null)
            {
                yield break;
            }

            // Only publicly constructible clients should get the Settings constructor.
            // Internal clients (e.g., those made internal via custom code) cannot be
            // constructed by consumers, so a public Settings constructor is not useful.
            if (!DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public))
            {
                yield break;
            }

            var settingsParam = new ParameterProvider(SettingsParamName, $"The settings for {Name}.", ClientSettings.Type);
            var experimentalAttr = new AttributeStatement(typeof(ExperimentalAttribute), [Literal(ClientSettingsProvider.ClientSettingsDiagnosticId)]);

            // Build the arguments for the this(...) internal constructor initializer:
            // this(AuthenticationPolicy.Create(settings), settings?.Endpoint, otherParams..., settings?.Options)
            var args = new List<ValueExpression>();

            // auth policy argument: AuthenticationPolicy.Create(settings)
#pragma warning disable SCME0002
            args.Add(Static(typeof(AuthenticationPolicy)).Invoke("Create", settingsParam));
#pragma warning restore SCME0002

            // endpoint argument - we know EndpointProperty is not null at this point
            args.Add(new MemberExpression(new NullConditionalExpression(settingsParam), ClientSettings.GetSettingPropertyName(ClientSettings.EndpointProperty.Name)));

            // other required parameters (non-auth, non-endpoint) in primary constructor order
            foreach (var param in ClientSettings.OtherRequiredParams)
            {
                var propName = ClientSettings.GetSettingPropertyName(GetClientParameterPropertyName(ClientSettings, param));
                var propAccess = new MemberExpression(new NullConditionalExpression(settingsParam), propName);
                // Value types (enums, primitives) need ?? default since null-conditional returns T?
                ValueExpression arg = param.Type.IsValueType
                    ? propAccess.NullCoalesce(Default)
                    : propAccess;
                args.Add(arg);
            }

            // options argument
            args.Add(new MemberExpression(new NullConditionalExpression(settingsParam), ClientSettings.GetSettingPropertyName("Options")));

            var settingsConstructor = new ConstructorProvider(
                new ConstructorSignature(
                    Type,
                    $"Initializes a new instance of {Name} from a <see cref=\"{ClientSettings.Type.Name}\"/>.",
                    MethodSignatureModifiers.Public,
                    [settingsParam],
                    attributes: [experimentalAttr],
                    initializer: new ConstructorInitializer(false, args)),
                MethodBodyStatement.Empty,
                this,
                suppressions: ExperimentalApiHelpers.MergeSuppressions(
                    ClientSettings.EndpointProperty.Suppressions,
                    ClientSettings.OtherRequiredParams.SelectMany(parameter => ExperimentalApiHelpers.GetReferenceSuppressions(parameter.InputParameter?.Type))));

            yield return settingsConstructor;
        }

        private void AppendSubClientPublicConstructors(List<ConstructorProvider> constructors)
        {
            // For sub-clients that can be initialized individually, we need to create public constructors
            // with the same auth pattern as the root client.
            var primaryConstructors = new List<ConstructorProvider>();
            var secondaryConstructors = new List<ConstructorProvider>();

            var rootClient = GetRootClient();
            var clientOptionsParameter = rootClient?.ClientOptionsParameter;
            var clientOptionsProvider = rootClient?.ClientOptions;

            if (clientOptionsParameter == null || clientOptionsProvider == null)
            {
                return;
            }

            // Add the internal AuthenticationPolicy constructor first — public constructors chain to it.
            var authPolicyParam = new ParameterProvider(
                "authenticationPolicy",
                $"The authentication policy to use for pipeline creation.",
                new CSharpType(typeof(AuthenticationPolicy), isNullable: true));

            var requiredNonAuthParams = GetRequiredParameters(null);
            ParameterProvider[] internalConstructorParameters = [authPolicyParam, _endpointParameter, .. requiredNonAuthParams, clientOptionsParameter];

            var internalConstructor = new ConstructorProvider(
                new ConstructorSignature(Type, PublicCtorDescription, MethodSignatureModifiers.Internal, internalConstructorParameters),
                BuildPrimaryConstructorBody(internalConstructorParameters, null, authPolicyParam, clientOptionsProvider, clientOptionsParameter, addExplicitValidation: true),
                this);
            primaryConstructors.Add(internalConstructor);

            // Add public constructors with auth — same pattern as root client
            if (_apiKeyAuthFields != null)
            {
                AppendSubClientPublicConstructorsForAuth(_apiKeyAuthFields, primaryConstructors, secondaryConstructors);
            }
            if (_oauth2Fields != null)
            {
                AppendSubClientPublicConstructorsForAuth(_oauth2Fields, primaryConstructors, secondaryConstructors);
            }

            bool onlyContainsUnsupportedAuth = _inputAuth != null && _apiKeyAuthFields == null && _oauth2Fields == null;
            if (_apiKeyAuthFields == null && _oauth2Fields == null)
            {
                AppendSubClientPublicConstructorsForAuth(null, primaryConstructors, secondaryConstructors, onlyContainsUnsupportedAuth);
            }

            constructors.AddRange(secondaryConstructors);
            constructors.AddRange(primaryConstructors);

            // Add Settings constructor for individually-initialized sub-clients
            foreach (var settingsConstructor in BuildSettingsConstructors())
            {
                constructors.Add(settingsConstructor);
            }

            void AppendSubClientPublicConstructorsForAuth(
                AuthFields? authFields,
                List<ConstructorProvider> primaryConstructors,
                List<ConstructorProvider> secondaryConstructors,
                bool onlyContainsUnsupportedAuth = false)
            {
                // Public constructor with credential parameter — delegates to the internal constructor via this(...).
                var requiredParameters = GetRequiredParameters(authFields?.AuthField);
                ParameterProvider[] primaryConstructorParameters = [_endpointParameter, .. requiredParameters, clientOptionsParameter];
                var constructorModifier = onlyContainsUnsupportedAuth ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public;

                // Build the auth policy expression for the this() initializer
                ValueExpression authPolicyArg = BuildAuthPolicyArgument(authFields, requiredParameters);
                var initializerArgs = new List<ValueExpression> { authPolicyArg, _endpointParameter };
                string? authParamName = authFields != null
                    ? (authFields.AuthField.Name != TokenProviderFieldName ? CredentialParamName : authFields.AuthField.AsParameter.Name)
                    : null;
                foreach (var p in requiredParameters)
                {
                    if (authParamName == null || p.Name != authParamName)
                    {
                        initializerArgs.Add(p);
                    }
                }
                initializerArgs.Add(clientOptionsParameter!);

                var primaryConstructor = new ConstructorProvider(
                    new ConstructorSignature(Type, PublicCtorDescription, constructorModifier, primaryConstructorParameters,
                        initializer: new ConstructorInitializer(false, initializerArgs)),
                    MethodBodyStatement.Empty,
                    this);
                primaryConstructors.Add(primaryConstructor);

                // If the endpoint parameter contains an initialization value, it is not required.
                ParameterProvider[] secondaryConstructorParameters = _endpointParameter.InitializationValue is null
                    ? [_endpointParameter, .. requiredParameters]
                    : [.. requiredParameters];
                var secondaryConstructor = BuildSecondaryConstructor(secondaryConstructorParameters, primaryConstructorParameters, constructorModifier);

                secondaryConstructors.Add(secondaryConstructor);

                // When endpoint has a default value and there are required parameters,
                // add an additional constructor that accepts required parameters + options.
                if (_endpointParameter.InitializationValue is not null && requiredParameters.Count > 0)
                {
                    ParameterProvider[] simplifiedConstructorWithOptionsParameters = [.. requiredParameters, clientOptionsParameter];
                    var simplifiedConstructorWithOptions = BuildSecondaryConstructor(simplifiedConstructorWithOptionsParameters, primaryConstructorParameters, constructorModifier);
                    secondaryConstructors.Add(simplifiedConstructorWithOptions);
                }
            }
        }

        private ClientProvider? GetRootClient()
        {
            var currentClient = _inputClient;
            var visited = new HashSet<InputClient>();
            while (currentClient.Parent != null)
            {
                if (!visited.Add(currentClient))
                {
                    // Circular reference detected - return current client
                    break;
                }
                currentClient = currentClient.Parent;
            }
            return ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(currentClient);
        }

        private IReadOnlyList<ParameterProvider> GetRequiredParameters(FieldProvider? authField)
        {
            List<ParameterProvider> requiredParameters = [];

            foreach (var parameter in _allClientParameters)
            {
                if (parameter.IsRequired && !parameter.IsApiVersion &&
                    (parameter is not InputEndpointParameter ||
                     parameter is InputEndpointParameter endpointParameter && !endpointParameter.IsEndpoint))
                {
                    ParameterProvider? currentParam = CreateParameter(parameter);
                    if (currentParam != null)
                    {
                        requiredParameters.Add(currentParam);
                    }
                }
            }

            if (authField != null)
            {
                var authParameter = authField.AsParameter;
                if (authField.Name != TokenProviderFieldName)
                {
                    authParameter.Update(name: CredentialParamName);
                }
                requiredParameters.Add(authParameter);
            }

            return requiredParameters;
        }

        private ParameterProvider? CreateParameter(InputParameter parameter)
        {
            var param = CreateClientParameter(parameter);
            if (param != null)
            {
                param.Field = Fields.FirstOrDefault(f => f.Name == "_" + parameter.Name.ToVariableName());
            }

            return param;
        }

        internal ParameterProvider? CreateClientParameter(InputParameter input)
        {
            var parameter = ScmCodeModelGenerator.Instance.TypeFactory.CreateParameter(input);
            if (parameter != null)
            {
                NormalizeClientParameter(input, parameter);
            }
            return parameter;
        }

        private void NormalizeClientParameter(InputParameter input, ParameterProvider parameter)
        {
            if (!DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public))
            {
                return;
            }
            if (_inputClient.Parent is { } parent && CanBeInitializedByParent(_inputClient) &&
                !_inputClient.InitializedBy.HasFlag(InputClientInitializedBy.Individually))
            {
                var factory = ScmCodeModelGenerator.Instance.TypeFactory;
                var parentName = factory.ClientNames.TryGetValue(parent, out var allocatedName)
                    ? allocatedName : GetClientNameCandidate(parent).Name;
                var parentNamespace = string.IsNullOrEmpty(parent.Namespace) ? factory.PrimaryNamespace : factory.GetCleanNameSpace(parent.Namespace);
                var customParent = ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(parentNamespace, parentName);
                if (customParent is not null && !MethodSignatureHelper.IsPublicApi(customParent.DeclarationModifiers))
                {
                    return;
                }
            }

            var projectedName = ProjectClientParameterName(input, parameter.Name);
            if (projectedName == parameter.Name)
            {
                return;
            }

            _clientParameterNameOwners ??= BuildClientParameterNameOwners();
            if (HasOtherOwner(_clientParameterNameOwners, projectedName, input))
            {
                return;
            }

            parameter.Update(name: projectedName);
        }

        private Dictionary<string, HashSet<InputParameter>> BuildClientParameterNameOwners()
        {
            var owners = new Dictionary<string, HashSet<InputParameter>>(StringComparer.Ordinal);
            foreach (var input in GetClientInitializationParameters())
            {
                var parameter = ScmCodeModelGenerator.Instance.TypeFactory.CreateParameter(input);
                if (parameter != null)
                {
                    AddNameOwner(owners, parameter.Name, input);
                    AddNameOwner(owners, ProjectClientParameterName(input, parameter.Name), input);
                }
            }
            return owners;
        }

        private static string ProjectClientParameterName(InputParameter input, string name)
        {
            var originalName = input.Type.IsDateTimeInputType() ? input.Name.NormalizeDateTimeSuffix() : input.Name;
            return input.IsExactName || name != originalName ? name : originalName.NormalizeCSharpAcronyms(useCamelCase: true);
        }

        private static void AddNameOwner(Dictionary<string, HashSet<InputParameter>> owners, string name, InputParameter input)
        {
            if (!owners.TryGetValue(name, out var inputs))
            {
                owners.Add(name, inputs = new HashSet<InputParameter>(ReferenceEqualityComparer.Instance));
            }
            inputs.Add(input);
        }

        private static bool HasOtherOwner(Dictionary<string, HashSet<InputParameter>> owners, string name, InputParameter input)
            => owners.TryGetValue(name, out var inputs) && (inputs.Count > 1 || !inputs.Contains(input));

        internal string GetClientParameterPropertyName(TypeProvider enclosingType, ParameterProvider parameter)
        {
            var name = parameter.Name.ToIdentifierName();
            if (parameter.InputParameter is not { IsExactName: false } input)
            {
                return name;
            }

            var constructorParameterName = input.Type.IsDateTimeInputType() ? input.Name.NormalizeDateTimeSuffix() : input.Name;
            bool options = enclosingType is ClientOptionsProvider;
            if (parameter.Name != constructorParameterName.NormalizeCSharpAcronyms(useCamelCase: true) &&
                !(options && parameter.Name == constructorParameterName))
            {
                return name;
            }

            var originalParameterName = options ? input.Name : constructorParameterName;
            var originalName = originalParameterName.ToIdentifierName();
            name = MethodSignatureHelper.IsPublicApi(enclosingType.DeclarationModifiers)
                ? originalParameterName.NormalizeCSharpAcronyms(useCamelCase: true).ToIdentifierName().NormalizeCSharpAcronyms()
                : originalName;
            var customProperties = enclosingType.CustomCodeView?.Properties ?? [];
            if (name != originalName)
            {
                if (name == enclosingType.Name ||
                    enclosingType is ClientOptionsProvider clientOptions &&
                    clientOptions.VersionProperties?.Values.Any(property => property.Name == name) == true ||
                    enclosingType.CustomCodeView?.Methods.Any(method =>
                    method.Signature.ExplicitInterface is null && method.Signature.Name == name) == true)
                {
                    return originalName;
                }
                var key = (Options: options, Public: DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public));
                if (!_clientPropertyNameOwners.TryGetValue(key, out var owners))
                {
                    owners = BuildClientPropertyNameOwners(key.Options);
                    _clientPropertyNameOwners.Add(key, owners);
                }
                if (HasOtherOwner(owners, name, input))
                {
                    return originalName;
                }
                if (customProperties.Any(p => p.Name == name && p.OriginalName != null &&
                    p.OriginalName != originalName && p.OriginalName != name) ||
                    enclosingType.CustomCodeView?.Fields.Any(field => field.Name == name && field.Attributes.Any(attribute =>
                        attribute.Type.Name == CodeGenAttributes.CodeGenMemberAttributeName &&
                        attribute.Arguments.FirstOrDefault() is LiteralExpression { Literal: string target } &&
                        target != originalName && target != name)) == true)
                {
                    return originalName;
                }
            }
            if (customProperties.Any(p => p.Name == name || p.OriginalName == name))
            {
                return name;
            }
            if (customProperties.Any(p => p.Name == originalName || p.OriginalName == originalName) ||
                enclosingType.LastContractView?.Properties.Any(p =>
                    p.Name == originalName && MethodSignatureHelper.IsPublicApi(p.Modifiers) &&
                    p.Type.WithNullable(false).AreNamesEqual(parameter.Type.WithNullable(false))) == true)
            {
                return originalName;
            }
            return name;
        }

        private Dictionary<string, HashSet<InputParameter>> BuildClientPropertyNameOwners(bool options)
        {
            var owners = new Dictionary<string, HashSet<InputParameter>>(StringComparer.Ordinal);
            foreach (var input in GetClientInitializationParameters())
            {
                if (input.IsApiVersion || (options ? input.DefaultValue is null :
                    !input.IsRequired && input is not InputEndpointParameter { IsEndpoint: true }))
                {
                    continue;
                }
                var parameter = CreateClientParameter(input);
                if (parameter is null)
                {
                    continue;
                }
                var constructorName = input.Type.IsDateTimeInputType() ? input.Name.NormalizeDateTimeSuffix() : input.Name;
                var originalName = options ? input.Name : constructorName;
                bool projected = !input.IsExactName &&
                    (parameter.Name == constructorName.NormalizeCSharpAcronyms(useCamelCase: true) ||
                        options && parameter.Name == constructorName);
                var name = projected ? originalName.ToIdentifierName() : parameter.Name.ToIdentifierName();
                AddNameOwner(owners, name, input);
                AddNameOwner(owners, projected
                    ? originalName.NormalizeCSharpAcronyms(useCamelCase: true).ToIdentifierName().NormalizeCSharpAcronyms()
                    : name, input);
            }
            return owners;
        }

        private MethodBodyStatement[] BuildPrimaryConstructorBody(IReadOnlyList<ParameterProvider> primaryConstructorParameters, AuthFields? authFields, ParameterProvider? authPolicyParam, ClientOptionsProvider? clientOptionsProvider, ParameterProvider? clientOptionsParameter, bool addExplicitValidation = false)
        {
            if (clientOptionsProvider is null || clientOptionsParameter is null)
            {
                return [MethodBodyStatement.Empty];
            }

            List<MethodBodyStatement> body = [];
            // Add parameter validation assertions explicitly only for internal constructors.
            // The framework's automatic validation only applies to public methods, so internal
            // implementation constructors need explicit validation since they contain the body.
            if (addExplicitValidation)
            {
                bool hasValidation = false;
                foreach (var p in primaryConstructorParameters)
                {
                    if (p.Validation != ParameterValidationType.None)
                    {
                        body.Add(ArgumentSnippets.ValidateParameter(p));
                        hasValidation = true;
                    }
                }
                if (hasValidation)
                {
                    body.Add(MethodBodyStatement.EmptyLine);
                }
            }

            AssignmentExpression endpointAssignment;
            if (_endpointParameter.Type.Equals(typeof(string)))
            {
                var serverTemplate = _inputEndpointParam!.ServerUrlTemplate;
                // Build the URI by converting the named placeholders to indexed placeholders and collecting arguments
                var (convertedTemplate, templateArgs) = ConvertUriTemplateToFormattableString(serverTemplate!, primaryConstructorParameters);
                endpointAssignment = EndpointField.Assign(
                    New.Instance(typeof(Uri),
                        new FormattableStringExpression(convertedTemplate, templateArgs)));
            }
            else
            {
                endpointAssignment = EndpointField.Assign(_endpointParameter);
            }
            body.Add(clientOptionsParameter.Assign(clientOptionsParameter.InitializationValue!, nullCoalesce: true).Terminate());
            body.Add(MethodBodyStatement.EmptyLine);
            body.Add(endpointAssignment.Terminate());

            // add other parameter assignments to their corresponding fields
            foreach (var p in primaryConstructorParameters)
            {
                if (p.Field != null)
                {
                    body.Add(p.Field.Assign(p).Terminate());
                }
            }

            // handle pipeline property
            var userAgentPolicy = This.ToApi<ClientPipelineApi>().UserAgentPolicy(Type);

            List<ValueExpression> perRetryPoliciesList = [];
            if (userAgentPolicy != null)
            {
                perRetryPoliciesList.Add(userAgentPolicy);
            }

            ValueExpression perRetryPolicies;
            if (authPolicyParam != null)
            {
                // Internal implementation constructor: generate a runtime null check for the auth policy.
                // No-auth clients pass null, so we must guard against adding null to the policies array.
                var pipelinePolicyType = ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.PipelinePolicyType;
                var perRetryWithoutAuth = New.Array(pipelinePolicyType, isInline: true, [.. perRetryPoliciesList]);
                var perRetryWithAuth = New.Array(pipelinePolicyType, isInline: true, [.. perRetryPoliciesList, authPolicyParam]);

                body.Add(new IfElseStatement(
                    authPolicyParam.NotEqual(Null),
                    PipelineProperty.Assign(This.ToApi<ClientPipelineApi>().Create(clientOptionsParameter, perRetryWithAuth)).Terminate(),
                    PipelineProperty.Assign(This.ToApi<ClientPipelineApi>().Create(clientOptionsParameter, perRetryWithoutAuth)).Terminate()));
            }
            else
            {
                switch (authFields)
                {
                    case ApiKeyFields keyAuthFields:
                        ValueExpression? keyPrefixExpression = keyAuthFields.AuthorizationApiKeyPrefixField != null ? (ValueExpression)keyAuthFields.AuthorizationApiKeyPrefixField : null;
                        perRetryPoliciesList.Add(This.ToApi<ClientPipelineApi>().KeyAuthorizationPolicy(keyAuthFields.AuthField, keyAuthFields.AuthorizationHeaderField, keyPrefixExpression));
                        perRetryPolicies = New.Array(ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.PipelinePolicyType, isInline: true, [.. perRetryPoliciesList]);
                        break;
                    case OAuth2Fields oauth2AuthFields:
                        perRetryPoliciesList.Add(This.ToApi<ClientPipelineApi>().TokenAuthorizationPolicy(oauth2AuthFields.AuthField, oauth2AuthFields.AuthorizationScopesField));
                        perRetryPolicies = New.Array(ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.PipelinePolicyType, isInline: true, [.. perRetryPoliciesList]);
                        break;
                    default:
                        perRetryPolicies = New.Array(ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.PipelinePolicyType, isInline: true, [.. perRetryPoliciesList]);
                        break;
                }

                body.Add(PipelineProperty.Assign(This.ToApi<ClientPipelineApi>().Create(clientOptionsParameter, perRetryPolicies)).Terminate());
            }

            foreach (var f in Fields)
            {
                var fieldInfo = _apiVersionFields?.FirstOrDefault(fieldInfo => fieldInfo.Field == f);
                if (fieldInfo?.CorrespondingOptionsProperty != null)
                {
                    body.Add(f.Assign(clientOptionsParameter.Property(fieldInfo.CorrespondingOptionsProperty.Name)).Terminate());
                }
            }

            return [.. body];
        }

        /// <summary>
        /// Builds the ValueExpression for the AuthenticationPolicy argument passed to the internal constructor initializer.
        /// </summary>
        private ValueExpression BuildAuthPolicyArgument(AuthFields? authFields, IReadOnlyList<ParameterProvider> requiredParameters)
        {
            if (authFields is ApiKeyFields keyFields)
            {
                // ApiKeyAuthenticationPolicy.CreateHeaderApiKeyPolicy(credential, AuthorizationHeader, prefix?)
                var credParam = requiredParameters.FirstOrDefault(p => p.Name == CredentialParamName);
                if (credParam != null)
                {
                    ValueExpression? keyPrefixExpression = keyFields.AuthorizationApiKeyPrefixField != null ? (ValueExpression)keyFields.AuthorizationApiKeyPrefixField : null;
                    return This.ToApi<ClientPipelineApi>().KeyAuthorizationPolicy(credParam, keyFields.AuthorizationHeaderField, keyPrefixExpression);
                }
            }
            else if (authFields is OAuth2Fields oauth2Fields)
            {
                // new BearerTokenPolicy(tokenProvider, AuthorizationScopes)
                // The param name is derived from the field name: _tokenProvider → tokenProvider, _tokenCredential → credential
                var credParam = requiredParameters.FirstOrDefault(p =>
                    p.Name == TokenProviderFieldName.ToVariableName() ||
                    p.Name == CredentialParamName);
                if (credParam != null)
                {
                    return This.ToApi<ClientPipelineApi>().TokenAuthorizationPolicy(credParam, oauth2Fields.AuthorizationScopesField);
                }
            }

            return Null;
        }

        /// <summary>
        /// Builds the secondary constructor for the client. The secondary constructor contains all required parameters as arguments.
        /// </summary>
        /// <param name="secondaryConstructorParameters">The required parameters for the client.</param>
        /// <param name="primaryCtorOrderedParams">The ordered parameters for the primary constructor.</param>
        private ConstructorProvider BuildSecondaryConstructor(
            IReadOnlyList<ParameterProvider> secondaryConstructorParameters,
            IReadOnlyList<ParameterProvider> primaryCtorOrderedParams,
            MethodSignatureModifiers modifier)
        {
            // Build a set of parameter names that are in the secondary constructor
            var secondaryParamNames = new HashSet<string>(secondaryConstructorParameters.Select(p => p.Name));

            // initialize the arguments to reference the primary constructor
            // For parameters in the secondary constructor, use the parameter itself
            // For parameters not in the secondary constructor, use their initialization value
            var primaryCtorInitializer = new ConstructorInitializer(
                false,
                [.. primaryCtorOrderedParams.Select(p => secondaryParamNames.Contains(p.Name) ? p : (p.InitializationValue ?? p))
             ]);
            var constructorSignature = new ConstructorSignature(
                Type,
                PublicCtorDescription,
                modifier,
                secondaryConstructorParameters,
                initializer: primaryCtorInitializer);

            return new ConstructorProvider(
                constructorSignature,
                MethodBodyStatement.Empty,
                this);
        }

        public ScmMethodProviderCollection GetMethodCollectionByOperation(InputOperation operation, TypeProvider? backCompatProvider = null)
        {
            if (backCompatProvider != null && backCompatProvider != this)
            {
                if (_backCompatProvider != backCompatProvider)
                {
                    _backCompatProvider = backCompatProvider;
                    CleanOperationNames(_inputClient);
                    // Only reset the cached methods (and the underlying RestClient methods)
                    // so they are rebuilt with the new backcompat provider. Do NOT call full
                    // Reset() — that would discard properties/constructors/fields applied by
                    // visitors that may have already run (e.g., Azure DistributedTracingVisitor's
                    // ClientDiagnostics property).
                    ResetMethods();
                    _restClient?.ResetMethods();
                    _methodCache = null;
                }
            }
            else if (_backCompatProvider != null)
            {
                _backCompatProvider = null;
                CleanOperationNames(_inputClient);
                ResetMethods();
                _restClient?.ResetMethods();
                _methodCache = null;
            }
            _ = Methods; // Ensure methods are built
            return MethodCache[operation];
        }

        protected override ScmMethodProvider[] BuildMethods()
        {
            var subClients = _subClients.Value;
            var subClientCount = subClients.Count;
            List<ScmMethodProvider> methods = new List<ScmMethodProvider>((_inputClient.Methods.Count * 4) + subClientCount);

            foreach (var serviceMethod in _inputClient.Methods)
            {
                var clientMethods = ScmCodeModelGenerator.Instance.TypeFactory.CreateMethods(serviceMethod, this);
                if (clientMethods != null)
                {
                    MethodCache[serviceMethod.Operation] = clientMethods;
                    methods.AddRange(clientMethods);
                }
            }

            if (subClientCount == 0)
            {
                return [.. methods];
            }

            var parentClientProperties = Properties.ToDictionary(p => p.Name.ToVariableName());
            var parentClientFields = Fields.ToDictionary(f => f.Name.ToVariableName());

            // Build factory accessor methods for the sub-clients
            foreach (var subClient in subClients)
            {
                if (subClient._clientCachingField is null)
                {
                    continue;
                }

                var cachedClientFieldVar = new VariableExpression(subClient.Type, subClient._clientCachingField.Declaration).AsArgument(isRef: true);
                List<ValueExpression> subClientConstructorArgs = new(3);
                List<ParameterProvider> accessorMethodParams = [];

                // Identify subclient-specific parameters by comparing with the parent's input parameters.
                // Parameters present on both parent and subclient are shared (sourced from parent fields/properties).
                var subClientSpecificParamNames = subClient._inputClient.Parameters
                    .Where(p => !IsSupersededByClientParameter(p, _effectiveClientParamNames.Value))
                    .Select(p => p.Name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                // Populate constructor arguments, collecting subclient-specific params for the accessor method signature
                foreach (var param in subClient._subClientInternalConstructorParams.Value)
                {
                    var sourceName = param.Field?.AsParameter.Name ?? param.Name;
                    if (parentClientProperties.TryGetValue(sourceName, out var parentProperty))
                    {
                        subClientConstructorArgs.Add(parentProperty);
                    }
                    else if (parentClientFields.TryGetValue(sourceName, out var parentField))
                    {
                        subClientConstructorArgs.Add(parentField);
                    }
                    else if (param.Field?.WireInfo?.IsApiVersion == true)
                    {
                        var correspondingApiVersionField = _apiVersionFields?
                            .FirstOrDefault(fieldData => fieldData.ServiceNamespace?.Equals(subClient._inputClient.Namespace) == true);
                        if (correspondingApiVersionField != null)
                        {
                            subClientConstructorArgs.Add(correspondingApiVersionField.Field);
                        }
                    }
                    else if (subClientSpecificParamNames.Contains(param.InputParameter?.Name ?? param.Name))
                    {
                        // This parameter is subclient-specific — expose it as an accessor method parameter.
                        var accessorParameter = param;
                        if (!MethodSignatureHelper.IsPublicApi(DeclarationModifiers) &&
                            param.InputParameter is { IsExactName: false } input)
                        {
                            var originalName = input.Type.IsDateTimeInputType() ? input.Name.NormalizeDateTimeSuffix() : input.Name;
                            if (param.Name != originalName && param.Name == originalName.NormalizeCSharpAcronyms(useCamelCase: true))
                            {
                                subClient._clientParameterNameOwners ??= subClient.BuildClientParameterNameOwners();
                                if (subClient._clientParameterNameOwners.TryGetValue(originalName, out var owners) && owners.Contains(input))
                                {
                                    accessorParameter = new ParameterProvider(originalName, param.Description, param.Type,
                                        param.DefaultValue, param.IsRef, param.IsOut, param.IsIn, param.IsParams, param.Attributes,
                                        param.Property, param.Field, param.InitializationValue, param.Location, param.WireInfo,
                                        param.Validation, input);
                                }
                            }
                        }
                        accessorMethodParams.Add(accessorParameter);
                        subClientConstructorArgs.Add(accessorParameter);
                    }
                }

                var factoryMethodName = GetClientAccessorName(subClient.Name);

                ScmMethodProvider factoryMethod;
                if (accessorMethodParams.Count > 0)
                {
                    // When the accessor requires extra parameters, caching is not appropriate
                    // (different parameter values may produce different client instances).
                    // Return a new instance directly.
                    factoryMethod = new ScmMethodProvider(
                        new(
                            factoryMethodName,
                            $"Initializes a new instance of {subClient.Type.Name}",
                            MethodSignatureModifiers.Public | MethodSignatureModifiers.Virtual,
                            subClient.Type,
                            null,
                            [.. accessorMethodParams]),
                        Return(New.Instance(subClient.Type, subClientConstructorArgs)),
                        this,
                        ScmMethodKind.Convenience);
                }
                else
                {
                    // No extra params - use the existing caching pattern
                    var interlockedCompareExchange = Static(typeof(Interlocked)).Invoke(
                        nameof(Interlocked.CompareExchange),
                        [cachedClientFieldVar, New.Instance(subClient.Type, subClientConstructorArgs), Null]);
                    factoryMethod = new ScmMethodProvider(
                        new(
                            factoryMethodName,
                            $"Initializes a new instance of {subClient.Type.Name}",
                            MethodSignatureModifiers.Public | MethodSignatureModifiers.Virtual,
                            subClient.Type,
                            null,
                            []),
                        // return Volatile.Read(ref _cachedClient) ?? Interlocked.CompareExchange(ref _cachedClient, new Client(_pipeline, _keyCredential, _endpoint), null) ?? _cachedClient;
                        Return(
                            Static(typeof(Volatile)).Invoke(nameof(Volatile.Read), cachedClientFieldVar)
                            .NullCoalesce(interlockedCompareExchange.NullCoalesce(subClient._clientCachingField))),
                        this,
                        ScmMethodKind.Convenience);
                }
                subClient._clientFactoryMethod = factoryMethod;
                methods.Add(factoryMethod);
            }

            return [.. methods];
        }

        protected sealed override IReadOnlyList<MethodProvider> BuildMethodsForBackCompatibility(IEnumerable<MethodProvider> originalMethods)
        {
            if (LastContractView?.Methods == null || LastContractView.Methods.Count == 0)
            {
                return [.. originalMethods];
            }

            // Snapshot the current signatures before the base reorders any of them in place, so we
            // can fix up convenience method bodies that call reordered protocol methods afterwards.
            var originalSignatures = new Dictionary<MethodProvider, MethodSignature>(ReferenceEqualityComparer.Instance);
            foreach (var method in originalMethods)
            {
                originalSignatures.TryAdd(method, method.Signature);
            }
            var continuationTokenMethods = GetNextLinkContinuationTokenMethods(originalSignatures.Keys);
            var result = BuildNextLinkMethodsForBackCompatibility(originalSignatures.Keys, continuationTokenMethods);

            // Determine which existing methods had their parameters reordered by the base and fix up
            // convenience method bodies that call the reordered protocol methods.
            var updatedSignatureToOriginal = new Dictionary<MethodSignature, MethodSignature>(MethodSignature.MethodSignatureComparer);
            var methodsWithReorderedParams = new List<MethodProvider>();
            foreach (var (method, originalSignature) in originalSignatures)
            {
                if (method.Signature.Name.Equals(originalSignature.Name)
                    && !method.Signature.Parameters.SequenceEqual(originalSignature.Parameters, ReferenceEqualityComparer.Instance))
                {
                    updatedSignatureToOriginal.TryAdd(method.Signature, originalSignature);
                    methodsWithReorderedParams.Add(method);
                }
            }

            if (methodsWithReorderedParams.Count > 0)
            {
                UpdateConvenienceMethodsForBackCompat(result, methodsWithReorderedParams, updatedSignatureToOriginal);
            }

            // The base adds hidden overloads for methods that gained new optional non-body parameters.
            // Where such an overload preserves a previous signature whose trailing parameter was a
            // CancellationToken, suppress AZC0002: making that parameter optional would create an
            // ambiguous call with the current method.
            // Retained nextLink implementations are original methods, not new shims, so they also
            // need this suppression when their CancellationToken remains required.
            foreach (var method in result)
            {
                if ((!originalSignatures.ContainsKey(method)
                        || method is ScmMethodProvider scmMethod && continuationTokenMethods?.ContainsKey(scmMethod) == true
                            && method.Signature.Parameters[^1].DefaultValue == null)
                    && PreviousSignatureEndsWithCancellationToken(method.Signature))
                {
                    method.Update(suppressions: ExperimentalApiHelpers.MergeSuppressions(method.Suppressions,
                    [
                        new SuppressionStatement(
                            inner: null,
                            code: Literal("AZC0002"),
                            justification: "Back-compat overload preserves the previous method signature where CancellationToken was the trailing parameter. Making it optional would introduce an ambiguous call with the new method.")
                    ]));
                }
            }

            return result;
        }

        private static Dictionary<ScmMethodProvider, ParameterProvider>? GetNextLinkContinuationTokenMethods(IEnumerable<MethodProvider> methods)
        {
            if (!ScmCodeModelGenerator.Instance.TypeFactory.ClientResponseApi.SupportsPageResumption)
            {
                return null;
            }

            Dictionary<ScmMethodProvider, ParameterProvider>? result = null;
            foreach (var method in methods.OfType<ScmMethodProvider>())
            {
                if (method.ServiceMethod is { } serviceMethod
                    && method.Signature.Parameters.FirstOrDefault(parameter =>
                        ScmMethodProviderCollection.ShouldOmitContinuationTokenParameter(serviceMethod, parameter.InputParameter)) is { } token)
                {
                    (result ??= []).TryAdd(method, token);
                }
            }
            return result;
        }

        private IReadOnlyList<MethodProvider> BuildNextLinkMethodsForBackCompatibility(
            IEnumerable<MethodProvider> originalMethods,
            Dictionary<ScmMethodProvider, ParameterProvider>? continuationTokenMethods)
        {
            if (continuationTokenMethods == null)
            {
                return base.BuildMethodsForBackCompatibility(originalMethods);
            }

            var tokenBearingSignatures = continuationTokenMethods.Keys
                .Select(method => (method.ServiceMethod, method.Kind, method.Signature.Name)).ToHashSet();

            var tokenlessMethods = originalMethods.OfType<ScmMethodProvider>()
                .Where(method => !continuationTokenMethods.ContainsKey(method)
                    && tokenBearingSignatures.Contains((method.ServiceMethod, method.Kind, method.Signature.Name)))
                .ToArray();
            var tokenlessSignatures = tokenlessMethods
                .Select(method => (method.ServiceMethod, method.Kind, method.Signature.Name)).ToHashSet();
            Dictionary<ScmMethodProvider, ParameterProvider>? hiddenTokenMethods = null;
            foreach (var method in continuationTokenMethods)
            {
                if (tokenlessSignatures.Contains((method.Key.ServiceMethod, method.Key.Kind, method.Key.Signature.Name))
                    || HasCustomTokenlessMethod(method.Key, method.Value))
                {
                    (hiddenTokenMethods ??= []).TryAdd(method.Key, method.Value);
                }
            }
            // Snapshot defaults before the base pass builds shims, and keep published tokenless methods
            // in the match set so regeneration does not replace them with required-parameter shims.
            var previousDefaults = GetContinuationTokenDefaults(hiddenTokenMethods);
            var compatibleMethods = base.BuildMethodsForBackCompatibility(originalMethods);
            var result = new List<MethodProvider>(compatibleMethods.Count);
            foreach (var method in compatibleMethods)
            {
                if (method is ScmMethodProvider scmMethod && !continuationTokenMethods.ContainsKey(scmMethod)
                    && tokenlessSignatures.Contains((scmMethod.ServiceMethod, scmMethod.Kind, scmMethod.Signature.Name)))
                {
                    continue;
                }
                result.Add(method);
            }
            result.AddRange(tokenlessMethods);

            foreach (var method in result.OfType<ScmMethodProvider>())
            {
                if (!continuationTokenMethods.ContainsKey(method))
                {
                    continue;
                }

                if (hiddenTokenMethods?.ContainsKey(method) != true)
                {
                    // A signature collision retains the ordinary token-bearing API. Protocol parameters
                    // become required only after the base pass has used their defaults to restore old overloads.
                    if (method.Kind == ScmMethodKind.Protocol && !method.IsPartialMethod
                        && method.ServiceMethod is { Operation.GenerateConvenienceMethod: true })
                    {
                        foreach (var parameter in method.Signature.Parameters)
                        {
                            parameter.DefaultValue = null;
                        }
                    }
                    continue;
                }

                method.Signature.Update(attributes:
                [
                    .. method.Signature.Attributes.Where(attribute => !attribute.Type.Equals(typeof(EditorBrowsableAttribute))),
                    new AttributeStatement(typeof(EditorBrowsableAttribute), FrameworkEnumValue(EditorBrowsableState.Never))
                ]);
                foreach (var parameter in method.Signature.Parameters)
                {
                    parameter.DefaultValue = null;
                }
            }

            RestoreContinuationTokenDefaults(result, previousDefaults);
            return result;
        }

        private bool HasCustomTokenlessMethod(ScmMethodProvider method, ParameterProvider token)
        {
            foreach (var custom in CustomCodeView?.Methods ?? [])
            {
                if (custom.IsPartialMethod || !MethodSignatureHelper.IsPublicApi(custom.Signature)
                    || custom.Signature.Name != method.Signature.Name
                    || custom.Signature.ReturnType?.AreNamesEqual(method.Signature.ReturnType) != true
                    || custom.Signature.Parameters.Count != method.Signature.Parameters.Count - 1
                    || ScmMethodProviderCollection.FindContinuationTokenParameterIndex(custom.Signature, token) >= 0)
                {
                    continue;
                }

                int customIndex = 0;
                bool matches = true;
                foreach (var parameter in method.Signature.Parameters)
                {
                    if (ReferenceEquals(parameter, token))
                    {
                        continue;
                    }
                    var customType = custom.Signature.Parameters[customIndex++].Type;
                    if (!parameter.Type.AreNamesEqual(customType)
                        || parameter.Type.IsNullable != customType.IsNullable && (parameter.Type.IsValueType || customType.IsValueType))
                    {
                        matches = false;
                        break;
                    }
                }
                if (matches)
                {
                    return true;
                }
            }
            return false;
        }

        private IReadOnlyList<(MethodSignature Signature, int TokenIndex, ValueExpression?[] Defaults)> GetContinuationTokenDefaults(
            Dictionary<ScmMethodProvider, ParameterProvider>? continuationTokenMethods)
        {
            if (continuationTokenMethods == null || LastContractView?.Methods is not { Count: > 0 } previousMethods)
            {
                return [];
            }

            var methodsByName = continuationTokenMethods.ToLookup(method => method.Key.Signature.Name);
            List<(MethodSignature Signature, int TokenIndex, ValueExpression?[] Defaults)>? result = null;
            foreach (var previous in previousMethods)
            {
                var signature = previous.Signature;
                if (!signature.Parameters.Any(parameter => parameter.DefaultValue != null))
                {
                    continue;
                }
                foreach (var method in methodsByName[signature.Name])
                {
                    if (method.Key.Signature.ReturnType?.AreNamesEqual(signature.ReturnType) != true)
                    {
                        continue;
                    }
                    int tokenIndex = ScmMethodProviderCollection.FindContinuationTokenParameterIndex(signature, method.Value);
                    if (tokenIndex < 0)
                    {
                        continue;
                    }

                    if (signature.Parameters.Skip(tokenIndex + 1).Any(parameter => parameter.DefaultValue != null))
                    {
                        (result ??= []).Add((signature, tokenIndex, signature.Parameters.Select(parameter => parameter.DefaultValue).ToArray()));
                    }
                    break;
                }
            }
            if (result == null)
            {
                return [];
            }
            return result;
        }

        private static void RestoreContinuationTokenDefaults(IReadOnlyList<MethodProvider> methods,
            IReadOnlyList<(MethodSignature Signature, int TokenIndex, ValueExpression?[] Defaults)> previousDefaults)
        {
            if (previousDefaults.Count == 0)
            {
                return;
            }

            // Require the token and preceding parameters to avoid ambiguity with the tokenless API,
            // but preserve published defaults after the token so callers can still omit CancellationToken.
            var hiddenMethods = new Dictionary<(string Name, int ParameterCount), List<MethodProvider>>();
            foreach (var method in methods)
            {
                if (method.Signature.Attributes.Any(attribute => attribute.Type.Equals(typeof(EditorBrowsableAttribute))))
                {
                    var key = (method.Signature.Name, method.Signature.Parameters.Count);
                    if (!hiddenMethods.TryGetValue(key, out var overloads))
                    {
                        overloads = [];
                        hiddenMethods.TryAdd(key, overloads);
                    }
                    overloads.Add(method);
                }
            }
            foreach (var (signature, tokenIndex, defaults) in previousDefaults)
            {
                if (!hiddenMethods.TryGetValue((signature.Name, signature.Parameters.Count), out var overloads)
                    || overloads.FirstOrDefault(method =>
                        MethodSignature.MethodSignatureComparer.Equals(method.Signature, signature)) is not { } legacyMethod)
                {
                    continue;
                }
                for (int i = tokenIndex + 1; i < signature.Parameters.Count; i++)
                {
                    legacyMethod.Signature.Parameters[i].DefaultValue = defaults[i];
                }
            }
        }

        private ParameterProvider BuildClientEndpointParameter()
        {
            _inputEndpointParam = _inputClient.Parameters
                .FirstOrDefault(p => p is InputEndpointParameter endpointParameter && endpointParameter.IsEndpoint) as InputEndpointParameter;
            if (_inputEndpointParam == null)
            {
                return KnownParameters.Endpoint;
            }

            var endpointParamType = ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(_inputEndpointParam.Type);
            if (endpointParamType == null)
            {
                return KnownParameters.Endpoint;
            }

            ValueExpression? initializationValue = _inputEndpointParam.DefaultValue != null
                ? New.Instance(endpointParamType, Literal(_inputEndpointParam.DefaultValue.Value))
                : null;

            if (endpointParamType.Equals(typeof(string)) && _inputEndpointParam.ServerUrlTemplate != null)
            {
                var parameter = new ParameterProvider(_inputEndpointParam);
                NormalizeClientParameter(_inputEndpointParam, parameter);
                return parameter;
            }

            // Must be a URI endpoint parameter
            return new(
                KnownParameters.Endpoint.Name,
                KnownParameters.Endpoint.Description,
                KnownParameters.Endpoint.Type,
                initializationValue: initializationValue)
            {
                Validation = ParameterValidationType.AssertNotNull
            };
        }

        /// <summary>
        /// Builds the endpoint parameter used by the internal constructor that a parent client uses
        /// to initialize this sub-client. The sub-client receives the already-resolved endpoint
        /// <see cref="Uri"/> from its parent (the parent's <c>_endpoint</c> field) and assigns it
        /// directly to its own <see cref="Uri"/>-typed <c>_endpoint</c> field. The server URL template
        /// is only expanded on the root client, so when the public/root endpoint parameter is a string
        /// hostname the sub-client must instead accept a <see cref="Uri"/> parameter to avoid a type
        /// mismatch between the parameter and both the field and the argument passed by the parent.
        /// </summary>
        private ParameterProvider BuildSubClientEndpointParameter()
        {
            if (!_endpointParameter.Type.Equals(typeof(string)))
            {
                return _endpointParameter;
            }

            return new(
                KnownParameters.Endpoint.Name,
                KnownParameters.Endpoint.Description,
                KnownParameters.Endpoint.Type)
            {
                Validation = ParameterValidationType.AssertNotNull
            };
        }

        /// Converts a URI template with named placeholders like "{Endpoint}/anomalydetector/{ApiVersion}"
        /// to a formattable string format with indexed placeholders like "{0}/anomalydetector/{1}"
        /// and returns the corresponding arguments.
        private (string Template, List<ValueExpression> Args) ConvertUriTemplateToFormattableString(
            string uriTemplate,
            IReadOnlyList<ParameterProvider> parameters)
        {
            // Build a lookup for parameters by name (case-insensitive)
            var paramsByName = new Dictionary<string, ParameterProvider>(StringComparer.OrdinalIgnoreCase);
            foreach (var param in parameters)
            {
                paramsByName[param.Name] = param;
            }

            // Also add the endpoint parameter explicitly (it may have a different name)
            if (!paramsByName.ContainsKey(_endpointParameter.Name))
            {
                paramsByName[_endpointParameter.Name] = _endpointParameter;
            }

            // The server template references the endpoint by its wire name, which may differ from the client name
            if (_inputEndpointParam?.SerializedName is { } endpointSerializedName)
            {
                paramsByName[endpointSerializedName] = _endpointParameter;
            }

            // Also add fields from _additionalClientFields
            foreach (var field in _additionalClientFields.Value)
            {
                // Field names are like "_apiVersion", parameter names are like "ApiVersion"
                var paramName = field.Name.TrimStart('_');
                if (!paramsByName.ContainsKey(paramName))
                {
                    paramsByName[paramName] = field.AsParameter;
                }
            }

            var args = new List<ValueExpression>();
            var result = new System.Text.StringBuilder();
            var templateSpan = uriTemplate.AsSpan();

            while (templateSpan.Length > 0)
            {
                var openBrace = templateSpan.IndexOf('{');
                if (openBrace < 0)
                {
                    // No more placeholders, append the rest
                    result.Append(templateSpan);
                    break;
                }

                // Append literal part before the placeholder
                result.Append(templateSpan.Slice(0, openBrace));
                templateSpan = templateSpan.Slice(openBrace + 1);

                var closeBrace = templateSpan.IndexOf('}');
                if (closeBrace < 0)
                {
                    // Malformed template, append remaining as-is
                    result.Append('{');
                    result.Append(templateSpan);
                    break;
                }

                var paramName = templateSpan.Slice(0, closeBrace).ToString();
                templateSpan = templateSpan.Slice(closeBrace + 1);

                // Find the corresponding parameter or field
                if (paramsByName.TryGetValue(paramName, out var param))
                {
                    result.Append('{');
                    result.Append(args.Count);
                    result.Append('}');
                    args.Add(param.Field ?? (ValueExpression)param);
                }
                else
                {
                    // Parameter not found - this is a configuration error
                    throw new InvalidOperationException(
                        $"URI template placeholder '{{{paramName}}}' in '{uriTemplate}' could not be resolved. " +
                        $"Available parameters: {string.Join(", ", paramsByName.Keys)}");
                }
            }

            return (result.ToString(), args);
        }

        private IReadOnlyList<ClientProvider> GetSubClients()
        {
            var subClients = new List<ClientProvider>(_inputClient.Children.Count);

            foreach (var client in _inputClient.Children)
            {
                var subClient = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
                if (subClient != null)
                {
                    subClients.Add(subClient);
                }
            }

            return subClients;
        }

        private IReadOnlyList<InputParameter> GetAllClientParameters()
        {
            var parameters = GetClientInitializationParameters().ToArray();

            foreach (var subClient in _subClients.Value)
            {
                // Only hoist ApiVersion parameters from sub-clients; other sub-client parameters should remain on the sub-client.
                // Auth parameters are handled separately via dedicated auth fields.
                parameters = parameters.Concat(subClient.GetAllClientParameters().Where(p => p.IsApiVersion)).DistinctBy(p => p.SerializedName ?? p.Name).ToArray();
            }

            return parameters;
        }

        internal IReadOnlyList<InputParameter> GetClientInitializationParameters()
            => ScmCodeModelGenerator.Instance.TypeFactory.GetClientInitializationParameters(_inputClient);

        internal static IReadOnlyList<InputParameter> BuildClientInitializationParameters(InputClient client)
        {
            var clientParamNames = GetEffectiveParameterNames(client.Parameters);
            // Initialization aliases supersede operation parameters; deduplicate by wire identity.
            return client.Parameters.Concat(
                client.Methods.SelectMany(m => m.Operation.Parameters)
                    .Where(p => p.Scope == InputParameterScope.Client)
                    .Where(p => !IsSupersededByClientParameter(p, clientParamNames)))
                .DistinctBy(p => p.SerializedName ?? p.Name).ToArray();
        }

        /// <summary>
        /// Determines whether a parameter is superseded by an existing client parameter,
        /// either by direct name match or via MethodParameterSegments.
        /// </summary>
        private static bool IsSupersededByClientParameter(InputParameter param, HashSet<string> clientParamNames)
        {
            if (clientParamNames.Contains(param.Name))
            {
                return true;
            }

            if (param.MethodParameterSegments is { Count: > 0 } segments &&
                clientParamNames.Contains(segments[0].Name))
            {
                return true;
            }

            return false;
        }

        private FieldProvider BuildTokenCredentialScopesField(InputOAuth2Auth oauth2Auth, CSharpType tokenCredentialType)
        {
            return tokenCredentialType.Equals(ClientPipelineProvider.Instance.TokenCredentialType)
                ? BuildTokenCredentialFlowsField(oauth2Auth)
                : BuildTokenCredentialScopesField(oauth2Auth);
        }

        private FieldProvider BuildTokenCredentialFlowsField(InputOAuth2Auth oauth2Auth)
        {
            List<DictionaryExpression> flows = [];
            foreach (InputOAuth2Flow flow in oauth2Auth.Flows)
            {
                var flowProperties = new Dictionary<ValueExpression, ValueExpression>
                {
                    // handle scopes by default
                    [new MemberExpression(typeof(GetTokenOptions), nameof(GetTokenOptions.ScopesPropertyName))] = New.Array(typeof(string), [.. flow.Scopes.Select(Literal)])
                };

                if (flow.TokenUrl != null)
                {
                    flowProperties[new MemberExpression(typeof(GetTokenOptions), nameof(GetTokenOptions.TokenUrlPropertyName))] = Literal(flow.TokenUrl);
                }
                if (flow.AuthorizationUrl != null)
                {
                    flowProperties[new MemberExpression(typeof(GetTokenOptions), nameof(GetTokenOptions.AuthorizationUrlPropertyName))] = Literal(flow.AuthorizationUrl);
                }
                if (flow.RefreshUrl != null)
                {
                    flowProperties[new MemberExpression(typeof(GetTokenOptions), nameof(GetTokenOptions.RefreshUrlPropertyName))] = Literal(flow.RefreshUrl);
                }

                flows.Add(New.Dictionary(typeof(string), typeof(object), flowProperties));
            }

            return new FieldProvider(
                FieldModifiers.Private | FieldModifiers.Static | FieldModifiers.ReadOnly,
                typeof(Dictionary<string, object>[]),
                TokenCredentialFlowsFieldName,
                this,
                description: $"The OAuth2 flows supported by the service.",
                initializationValue: New.Array(typeof(Dictionary<string, object>), false, [.. flows.Select(f => f)]));
        }

        private FieldProvider BuildTokenCredentialScopesField(InputOAuth2Auth oauth2Auth)
        {
            HashSet<string> scopes = [];
            foreach (InputOAuth2Flow flow in oauth2Auth.Flows)
            {
                foreach (var scope in flow.Scopes)
                {
                    scopes.Add(scope);
                }
            }

            return new FieldProvider(
                FieldModifiers.Private | FieldModifiers.Static | FieldModifiers.ReadOnly,
                typeof(string[]),
                TokenCredentialScopesFieldName,
                this,
                initializationValue: New.Array(typeof(string), [.. scopes.Select(Literal)]));
        }

        private static void UpdateConvenienceMethodsForBackCompat(
            IEnumerable<MethodProvider> currentMethods,
            List<MethodProvider> methodsWithReorderedParams,
            Dictionary<MethodSignature, MethodSignature> updatedSignatureToOriginal)
        {
            var updatedProtocolMethods = methodsWithReorderedParams
                .OfType<ScmMethodProvider>()
                .Where(m => m.Kind is ScmMethodKind.Protocol)
                .ToDictionary(m => m.Signature.Name);

            if (updatedProtocolMethods.Count == 0)
            {
                return;
            }

            foreach (var method in currentMethods)
            {
                if (method.BodyStatements is null || method is not ScmMethodProvider { Kind: ScmMethodKind.Convenience })
                {
                    continue;
                }

                if (!updatedProtocolMethods.TryGetValue(method.Signature.Name, out var protocolMethod)
                    || !updatedSignatureToOriginal.TryGetValue(protocolMethod.Signature, out var originalSignature))
                {
                    continue;
                }

                foreach (var statement in method.BodyStatements)
                {
                    if (statement is ExpressionStatement expressionStatement)
                    {
                        UpdateProtocolMethodInvocation(
                            expressionStatement.Expression,
                            originalSignature,
                            protocolMethod.Signature);
                    }
                }
            }
        }

        private static void UpdateProtocolMethodInvocation(
            ValueExpression expression,
            MethodSignature originalSignature,
            MethodSignature updatedSignature)
        {
            switch (expression)
            {
                case ClientResponseApi clientResponseApi:
                    UpdateProtocolMethodInvocation(clientResponseApi.Original, originalSignature, updatedSignature);
                    break;
                case ScopedApi scopedApi:
                    UpdateProtocolMethodInvocation(scopedApi.Original, originalSignature, updatedSignature);
                    break;
                case InvokeMethodExpression invokeExpr when invokeExpr.MethodSignature?.Name.Equals(updatedSignature.Name) == true:
                    ReorderMethodInvocationArguments(invokeExpr, originalSignature, updatedSignature);
                    break;
                case AssignmentExpression assignmentExpr:
                    UpdateProtocolMethodInvocation(assignmentExpr.Value, originalSignature, updatedSignature);
                    break;
                case KeywordExpression keywordExpr when keywordExpr.Expression != null:
                    UpdateProtocolMethodInvocation(keywordExpr.Expression, originalSignature, updatedSignature);
                    break;
                case ArgumentExpression argumentExpr:
                    UpdateProtocolMethodInvocation(argumentExpr.Expression, originalSignature, updatedSignature);
                    break;
            }
        }

        private static void ReorderMethodInvocationArguments(
            InvokeMethodExpression invocation,
            MethodSignature originalSignature,
            MethodSignature updatedSignature)
        {
            var argumentCount = invocation.Arguments.Count;
            if (argumentCount > originalSignature.Parameters.Count)
            {
                return;
            }

            var argumentsByName = new Dictionary<string, ValueExpression>(argumentCount);
            for (int i = 0; i < argumentCount; i++)
            {
                var argument = invocation.Arguments[i];
                var parameterName = argument is PositionalParameterReferenceExpression named
                    ? named.ParameterName
                    : originalSignature.Parameters[i].Name;
                argumentsByName.Add(parameterName, argument);
            }

            var reorderedArgs = new List<ValueExpression>(updatedSignature.Parameters.Count);
            bool requireNamedArgs = false;
            foreach (var param in updatedSignature.Parameters)
            {
                if (argumentsByName.TryGetValue(param.Name, out var arg))
                {
                    reorderedArgs.Add(requireNamedArgs && arg is not PositionalParameterReferenceExpression
                        ? param.PositionalReference(arg)
                        : arg);
                }
                else
                {
                    requireNamedArgs = true;
                }
            }

            if (reorderedArgs.Count == invocation.Arguments.Count
                && !reorderedArgs.SequenceEqual(invocation.Arguments))
            {
                invocation.Update(arguments: reorderedArgs);
            }
        }

        private static bool PreviousSignatureEndsWithCancellationToken(MethodSignature previousSignature)
        {
            if (previousSignature.Parameters.Count == 0)
            {
                return false;
            }

            var lastParam = previousSignature.Parameters[previousSignature.Parameters.Count - 1];
            return new CSharpType.CSharpTypeIgnoreNullableComparer().Equals(lastParam.Type, new CSharpType(typeof(CancellationToken)));
        }
    }
}
