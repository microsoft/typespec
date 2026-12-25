// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.TypeSpec.Generator.ClientModel.Primitives;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator.ClientModel
{
    public class ScmTypeFactory : TypeFactory
    {
        private Dictionary<InputClient, ClientProvider?>? _clientCache;
        private Dictionary<InputClient, ClientProvider?> ClientCache => _clientCache ??= [];

        private readonly Dictionary<InputClient, IReadOnlyList<InputParameter>> _clientInitializationParameters = [];
        internal IReadOnlyList<InputParameter> GetClientInitializationParameters(InputClient client)
        {
            if (!_clientInitializationParameters.TryGetValue(client, out var parameters))
            {
                parameters = ClientProvider.BuildClientInitializationParameters(client);
                _clientInitializationParameters.Add(client, parameters);
            }
            return parameters;
        }

        private IReadOnlyDictionary<InputClient, string>? _clientNames;
        internal IReadOnlyDictionary<InputClient, string> ClientNames => _clientNames ??= BuildClientNames();

        private IReadOnlyDictionary<InputClient, string> BuildClientNames()
        {
            var input = ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace;
            // A child can also be listed as a root; only repeated input objects are the same declaration.
            var candidates = input.Clients.Distinct().ToDictionary(client => client, ClientProvider.GetClientNameCandidate);
            var originalNamespaces = candidates.Keys.ToDictionary(client => client,
                client => string.IsNullOrEmpty(client.Namespace) ? PrimaryNamespace : GetCleanNameSpace(client.Namespace));
            var projectedSymbols = candidates.ToDictionary(pair => pair.Key,
                pair => GetGeneratedClientSymbols(pair.Key, pair.Value.FinalName, pair.Value.Namespace).ToArray());
            var originalSymbols = candidates.ToDictionary(pair => pair.Key,
                pair => GetGeneratedClientSymbols(pair.Key, pair.Value.OriginalName, originalNamespaces[pair.Key]).ToArray());
            var legacyNames = candidates.ToDictionary(pair => pair.Key,
                pair => pair.Key.IsExactName ? pair.Value.OriginalName : pair.Value.OriginalName.NormalizeLegacyCSharpAcronyms());
            var legacySymbols = candidates.ToDictionary(pair => pair.Key,
                pair => GetGeneratedClientSymbols(pair.Key, legacyNames[pair.Key], originalNamespaces[pair.Key]).ToArray());
            var symbolOwners = new Dictionary<string, HashSet<InputClient>>(StringComparer.OrdinalIgnoreCase);
            var accessorOwners = new Dictionary<(InputClient Parent, string Name), HashSet<InputClient>>();
            foreach (var client in candidates.Keys)
            {
                foreach (var symbol in projectedSymbols[client].Concat(originalSymbols[client]).Concat(legacySymbols[client]))
                {
                    if (!symbolOwners.TryGetValue(symbol.Name, out var owners))
                    {
                        symbolOwners.Add(symbol.Name, owners = new HashSet<InputClient>(ReferenceEqualityComparer.Instance));
                    }
                    owners.Add(client);
                }
                if (ClientProvider.CanBeInitializedByParent(client))
                {
                    foreach (var name in new[] { candidates[client].FinalName, candidates[client].OriginalName, legacyNames[client] }
                        .Select(ClientProvider.GetClientAccessorName).Distinct())
                    {
                        var key = (client.Parent!, name);
                        if (!accessorOwners.TryGetValue(key, out var owners))
                        {
                            accessorOwners.Add(key, owners = new HashSet<InputClient>(ReferenceEqualityComparer.Instance));
                        }
                        owners.Add(client);
                    }
                }
            }
            var allocatedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var allocatedAccessors = new HashSet<(InputClient Parent, string Name)>();
            var reservedTypes = GetReservedInputTypeNames(input.Models.Cast<InputType>().Concat(input.Enums));
            var result = new Dictionary<InputClient, string>();
            foreach (var (client, candidate) in candidates)
            {
                if (!candidate.CanRename)
                {
                    result.Add(client, candidate.Name);
                    continue;
                }
                var unchangedSymbols = originalSymbols[client].Select(symbol => (symbol.Name, symbol.Namespace)).ToHashSet();
                var originalCompanionCustomized = HasCompanionCustomization(client, originalSymbols[client]);
                var legacyCompanionCustomized = legacyNames[client] != candidate.OriginalName &&
                    HasCompanionCustomization(client, legacySymbols[client]);
                var conflicts = originalCompanionCustomized || legacyCompanionCustomized ||
                    accessorOwners.ContainsKey((client, candidate.FinalName)) ||
                    HasAccessorConflict(client, candidate.FinalName) ||
                    HasEnclosingMemberConflict(client, projectedSymbols[client]) ||
                    projectedSymbols[client].GroupBy(symbol => symbol.Name, StringComparer.OrdinalIgnoreCase)
                    .Any(group => group.Count() > 1) || projectedSymbols[client]
                    .Where(symbol => !symbol.Shared && !unchangedSymbols.Contains((symbol.Name, symbol.Namespace)))
                    .Any(symbol => reservedTypes.Contains((symbol.Name, symbol.Namespace)) ||
                        symbolOwners[symbol.Name].Count > 1);
                if (!conflicts)
                {
                    result.Add(client, candidate.Name);
                    continue;
                }

                var useLegacyFamily = !originalCompanionCustomized && legacyCompanionCustomized &&
                    legacySymbols[client].All(symbol => symbol.Shared ||
                        symbolOwners[symbol.Name].Count == 1 && symbolOwners[symbol.Name].Contains(client));
                var fallbackName = useLegacyFamily ? legacyNames[client] : candidate.OriginalName;
                var name = fallbackName;
                var symbols = useLegacyFamily ? legacySymbols[client] : originalSymbols[client];
                for (int suffix = 1; accessorOwners.ContainsKey((client, name)) || HasAccessorConflict(client, name) ||
                    HasEnclosingMemberConflict(client, symbols.Where(symbol => !symbol.Shared)) ||
                    symbols.GroupBy(symbol => symbol.Name, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1) ||
                    symbols.Any(symbol => !symbol.Shared &&
                    (allocatedNames.Contains(symbol.Name) || reservedTypes.Contains((symbol.Name, symbol.Namespace)) ||
                        symbolOwners.TryGetValue(symbol.Name, out var owners) && (owners.Count > 1 || !owners.Contains(client)))); suffix++)
                {
                    name = $"{fallbackName}{suffix}";
                    symbols = GetGeneratedClientSymbols(client, name, originalNamespaces[client]).ToArray();
                }
                allocatedNames.UnionWith(symbols.Select(symbol => symbol.Name));
                if (ClientProvider.CanBeInitializedByParent(client))
                {
                    allocatedAccessors.Add((client.Parent!, ClientProvider.GetClientAccessorName(name)));
                }
                result.Add(client, name);
            }
            return result;

            bool HasCompanionCustomization(InputClient client,
                IEnumerable<(string Name, string Namespace, bool Shared, ClientSymbolKind Kind)> symbols)
                => symbols.Any(symbol => symbol.Kind != ClientSymbolKind.Client &&
                    !projectedSymbols[client].Any(projected => projected.Kind == symbol.Kind &&
                        projected.Name == symbol.Name && projected.Namespace == symbol.Namespace) &&
                    (ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(symbol.Namespace, symbol.Name) is not null ||
                     ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInLastContract(symbol.Namespace, symbol.Name) is not null));

            bool HasAccessorConflict(InputClient client, string name)
            {
                if (!ClientProvider.CanBeInitializedByParent(client))
                {
                    return false;
                }
                var accessorName = ClientProvider.GetClientAccessorName(name);
                var key = (client.Parent!, accessorName);
                var parentName = ClientProvider.GetClientNameCandidate(client.Parent!);
                var customParent = ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(
                    parentName.Namespace, parentName.FinalName);
                return allocatedAccessors.Contains(key) ||
                    accessorOwners.TryGetValue(key, out var owners) && (owners.Count > 1 || !owners.Contains(client)) ||
                    accessorName == parentName.FinalName || accessorName == parentName.OriginalName ||
                    result.TryGetValue(client.Parent!, out var allocatedParentName) && accessorName == allocatedParentName ||
                    customParent?.Properties.Any(property => property.ExplicitInterface is null && property.Name == accessorName) == true ||
                    customParent?.Fields.Any(field => field.Name == accessorName) == true ||
                    ClientProvider.GetReservedOperationNames(client.Parent!).Contains(accessorName, StringComparer.Ordinal);
            }
        }

        private HashSet<(string Name, string Namespace)> GetReservedInputTypeNames(IEnumerable<InputType> declarations)
        {
            var result = new HashSet<(string Name, string Namespace)>();
            var inputTypes = declarations.ToArray();
            var unknownModels = inputTypes.OfType<InputModelType>().SelectMany(model =>
                model.DiscriminatedSubtypes.Values.Where(variant => variant.IsUnknownDiscriminatorModel));
            foreach (var type in inputTypes.Concat(unknownModels).Distinct().Where(type => type.External is null))
            {
                TypeProvider? provider = type switch
                {
                    InputModelType model => CreateModel(model),
                    InputEnumType inputEnum => CreateEnum(inputEnum),
                    _ => throw new InvalidOperationException("Unexpected declaration type.")
                };
                if (provider is not null)
                {
                    result.Add((provider.Name, provider.Type.Namespace));
                    result.UnionWith(GetAdditionalTypeNames(type, provider.Name, provider.Type.Namespace));
                }
            }
            return result;
        }

        private enum ClientSymbolKind { Client, Settings, Options }

        private bool HasEnclosingMemberConflict(InputClient client,
            IEnumerable<(string Name, string Namespace, bool Shared, ClientSymbolKind Kind)> symbols)
        {
            var operationNames = ClientProvider.GetReservedOperationNames(client).ToHashSet(StringComparer.Ordinal);
            foreach (var symbol in symbols)
            {
                if (symbol.Kind == ClientSymbolKind.Client)
                {
                    if (operationNames.Contains(symbol.Name))
                    {
                        return true;
                    }
                    continue;
                }
                bool options = symbol.Kind == ClientSymbolKind.Options;
                foreach (var parameter in GetClientInitializationParameters(client))
                {
                    if (parameter.IsApiVersion || (options ? parameter.DefaultValue is null :
                        !parameter.IsRequired && parameter is not InputEndpointParameter { IsEndpoint: true }))
                    {
                        continue;
                    }
                    var name = !options && !parameter.IsExactName && parameter.Type.IsDateTimeInputType()
                        ? parameter.Name.NormalizeDateTimeSuffix()
                        : parameter.Name;
                    if (name.ToIdentifierName() == symbol.Name)
                    {
                        return true;
                    }
                    var parameterName = CreateParameter(parameter)?.Name.ToIdentifierName();
                    if (parameterName == symbol.Name)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private IEnumerable<(string Name, string Namespace, bool Shared, ClientSymbolKind Kind)> GetGeneratedClientSymbols(
            InputClient client, string name, string typeNamespace)
        {
            yield return (name, typeNamespace, false, ClientSymbolKind.Client);
            var customClient = ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(typeNamespace, name);
            if (client.InitializedBy.HasFlag(InputClientInitializedBy.Individually) &&
                customClient?.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public) != false)
            {
                yield return ResolveSymbol(name + "Settings", false, ClientSymbolKind.Settings);
            }
            if (client.Parent is null)
            {
                yield return ResolveSymbol(ClientOptionsProvider.GetGeneratedName(client, name),
                    ClientOptionsProvider.UseSingletonInstance(client), ClientSymbolKind.Options);
            }

            (string Name, string Namespace, bool Shared, ClientSymbolKind Kind) ResolveSymbol(string generatedName, bool shared, ClientSymbolKind kind)
            {
                var custom = ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(typeNamespace, generatedName);
                return (custom?.Name ?? generatedName, custom?.Type.Namespace ?? typeNamespace, shared, kind);
            }
        }

        protected override IEnumerable<(string Name, string Namespace, string OriginalName)> GetReservedModelTypeNames()
            => ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Clients.Distinct().SelectMany(client =>
            {
                // Reserve metadata-only client families so model names can be allocated before parameter types.
                var candidate = ClientProvider.GetClientNameCandidate(client);
                var originalNamespace = string.IsNullOrEmpty(client.Namespace) ? PrimaryNamespace : GetCleanNameSpace(client.Namespace);
                return GetGeneratedClientSymbols(client, candidate.FinalName, candidate.Namespace)
                    .Concat(GetGeneratedClientSymbols(client, candidate.OriginalName, originalNamespace))
                    .Concat(GetGeneratedClientSymbols(client,
                        client.IsExactName ? candidate.OriginalName : candidate.OriginalName.NormalizeLegacyCSharpAcronyms(),
                        originalNamespace)).Distinct().Select(symbol =>
                    (symbol.Name, symbol.Namespace, symbol.Name == candidate.Name ? candidate.OriginalName : symbol.Name));
            });

        protected override IEnumerable<(string Name, string Namespace)> GetAdditionalTypeNames(InputType input, string name, string typeNamespace)
        {
            if (input is InputEnumType inputEnum)
            {
                var custom = ScmCodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(typeNamespace, name);
                bool fixedEnum = custom?.Type switch
                {
                    { IsValueType: true, IsStruct: true } => false,
                    { IsValueType: true, IsStruct: false } => true,
                    _ => !inputEnum.IsExtensible
                };
                if (fixedEnum)
                {
                    yield return (FixedEnumSerializationProvider.GetGeneratedName(name), typeNamespace);
                }
            }
        }

        protected override IEnumerable<string> GetReservedModelMemberNames(InputModelType model, string typeName)
            => MrwSerializationTypeDefinition.GetReservedMemberNames(model, typeName);

        public virtual CSharpType MatchConditionsType => typeof(PipelineMessageClassifier);

        public virtual IClientResponseApi ClientResponseApi => ClientResultProvider.Instance;

        public virtual IHttpResponseApi HttpResponseApi => PipelineResponseProvider.Instance;

        public virtual IHttpMessageApi HttpMessageApi => PipelineMessageProvider.Instance;

        public virtual IHttpRequestOptionsApi HttpRequestOptionsApi => RequestOptionsProvider.Instance;

        public virtual IExpressionApi<HttpRequestApi> HttpRequestApi => PipelineRequestProvider.Instance;

        public virtual IClientPipelineApi ClientPipelineApi => ClientPipelineProvider.Instance;

        public virtual IStatusCodeClassifierApi StatusCodeClassifierApi => PipelineMessageClassifierProvider.Instance;

        public virtual IRequestContentApi RequestContentApi => BinaryContentProvider.Instance;

        internal HashSet<InputModelType> RootInputModels
        {
            get
            {
                if (_rootInputModels == null)
                {
                    PopulateRootModels();
                }
                return _rootInputModels!;
            }
        }

        internal bool HasDynamicModels
            => _hasDynamicModels ??= ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Models.Any(m => m.IsDynamicModel);
        private bool? _hasDynamicModels;

        internal bool HasCompatibleDiscriminatedUnionBase(InputUnionType union) => HasCompatibleUnionBase(union);

        private HashSet<InputModelType>? _rootInputModels;

        internal HashSet<InputModelType> RootOutputModels
        {
            get
            {
                if (_rootOutputModels == null)
                {
                    PopulateRootModels();
                }
                return _rootOutputModels!;
            }
        }
        private HashSet<InputModelType>? _rootOutputModels;

        private void PopulateRootModels()
        {
            _rootInputModels = new HashSet<InputModelType>();
            _rootOutputModels = new HashSet<InputModelType>();
            foreach (var client in ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Clients)
            {
                foreach (var method in client.Methods)
                {
                    var operation = method.Operation;
                    var response = operation.Responses.FirstOrDefault(r => !r.IsErrorResponse);
                    // Include both service method and operation responses for output types
                    // Service methods will have the public response type for things like LROs, while operation responses
                    // will have the internal response types for paging operations
                    if (response?.BodyType is InputModelType inputModelType)
                    {
                        _rootOutputModels.Add(inputModelType);
                    }

                    PopulateRootOutputModelsFromTypeRecursive(method.Response.Type, _rootOutputModels, []);

                    if (operation.GenerateConvenienceMethod)
                    {
                        // For parameters, the operation parameters are sufficient.
                        foreach (var parameter in operation.Parameters)
                        {
                            if (parameter.Type is InputModelType modelType)
                            {
                                _rootInputModels.Add(modelType);
                            }
                        }
                    }
                }
            }
        }

        private static void PopulateRootOutputModelsFromTypeRecursive(InputType? type, HashSet<InputModelType> targetSet, HashSet<InputType> visited)
        {
            if (type == null)
            {
                return;
            }

            if (!visited.Add(type))
            {
                return;
            }

            switch (type)
            {
                case InputModelType modelType:
                    targetSet.Add(modelType);
                    break;
                case InputNullableType nullableType:
                    PopulateRootOutputModelsFromTypeRecursive(nullableType.Type, targetSet, visited);
                    break;
                case InputUnionType unionType:
                    foreach (var variantType in unionType.VariantTypes)
                    {
                        PopulateRootOutputModelsFromTypeRecursive(variantType, targetSet, visited);
                    }
                    break;
            }
        }

        /// <summary>
        /// Returns the serialization type providers for the given input type.
        /// </summary>
        /// <param name="inputType">The input type.</param>
        /// <param name="typeProvider">The type provider.</param>
        protected override IReadOnlyList<TypeProvider> CreateSerializationsCore(InputType inputType, TypeProvider typeProvider)
        {
            switch (inputType)
            {
                case InputModelType inputModel when typeProvider is ModelProvider modelProvider:
                    var providers = new List<TypeProvider>();
                    if ((inputModel.Usage & (InputModelTypeUsage.Json | InputModelTypeUsage.Xml)) != 0)
                    {
                        providers.Add(new MrwSerializationTypeDefinition(inputModel, modelProvider));
                    }
                    if (inputModel.Usage.HasFlag(InputModelTypeUsage.MultipartFormData))
                    {
                        providers.Add(new MultipartFormDataSerializationDefinition(inputModel, modelProvider));
                    }
                    return providers;
                case InputEnumType inputEnumType:
                    switch (typeProvider.CustomCodeView)
                    {
                        case { Type: { IsValueType: true, IsStruct: true } }:
                            return CreateExtensibleEnumSerializations(inputEnumType, typeProvider);
                        case { Type: { IsValueType: true, IsStruct: false } }:
                            return [new FixedEnumSerializationProvider(inputEnumType, typeProvider)];
                    }
                    if (inputEnumType.IsExtensible)
                    {
                        return CreateExtensibleEnumSerializations(inputEnumType, typeProvider);
                    }
                    return [new FixedEnumSerializationProvider(inputEnumType, typeProvider)];
                default:
                    return base.CreateSerializationsCore(inputType, typeProvider);
            }
        }

        private ExtensibleEnumSerializationProvider[] CreateExtensibleEnumSerializations(InputEnumType inputEnumType, TypeProvider typeProvider)
        {
            // if the underlying type is string, we don't need to generate serialization methods as we use ToString
            if (ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(inputEnumType)?.UnderlyingEnumType == typeof(string))
            {
                return [];
            }
            return [new ExtensibleEnumSerializationProvider(inputEnumType, typeProvider)];
        }

        public ClientProvider? CreateClient(InputClient inputClient)
        {
            if (ClientCache.TryGetValue(inputClient, out var client))
            {
                return client;
            }

            client = CreateClientCore(inputClient);

            foreach (var visitor in ScmCodeModelGenerator.Instance.Visitors)
            {
                if (visitor is ScmLibraryVisitor scmVisitor)
                {
                    client = scmVisitor.Visit(inputClient, client);
                }
            }

            ClientCache[inputClient] = client;

            if (client != null)
            {
                CSharpTypeMap[client.Type] = client;
            }

            return client;
        }

        protected virtual ClientProvider? CreateClientCore(InputClient inputClient) => new ClientProvider(inputClient);

        /// <summary>
        /// Factory method for creating a <see cref="ScmMethodProviderCollection"/> based on an input method <paramref name="serviceMethod"/>.
        /// </summary>
        /// <param name="serviceMethod">The <see cref="InputServiceMethod"/> to convert.</param>
        /// <param name="enclosingType">The <see cref="TypeProvider"/> that will contain the methods.</param>
        /// <returns>An instance of <see cref="ScmMethodProviderCollection"/> containing the chain of methods
        /// associated with the input service method, or <c>null</c> if no methods are constructed.
        /// </returns>
        internal ScmMethodProviderCollection? CreateMethods(InputServiceMethod serviceMethod, ClientProvider enclosingType)
        {
            ScmMethodProviderCollection? methods = new ScmMethodProviderCollection(serviceMethod, enclosingType);
            var visitors = ScmCodeModelGenerator.Instance.Visitors;

            foreach (var visitor in visitors)
            {
                if (visitor is ScmLibraryVisitor scmVisitor)
                {
                    methods = scmVisitor.Visit(serviceMethod, enclosingType, methods);
                }
            }
            return methods;
        }

        public virtual ValueExpression DeserializeJsonValue(
            CSharpType valueType,
            ScopedApi<JsonElement> element,
            ScopedApi<BinaryData> data,
            ScopedApi<ModelReaderWriterOptions> mrwOptionsParameter,
            SerializationFormat format)
            => MrwSerializationTypeDefinition.DeserializeJsonValueCore(valueType, element, data, mrwOptionsParameter, format);

        public virtual MethodBodyStatement SerializeJsonValue(
            CSharpType valueType,
            ValueExpression value,
            ScopedApi<Utf8JsonWriter> utf8JsonWriter,
            ScopedApi<ModelReaderWriterOptions> mrwOptionsParameter,
            SerializationFormat serializationFormat)
            => MrwSerializationTypeDefinition.SerializeJsonValueCore(valueType, value, utf8JsonWriter, mrwOptionsParameter, serializationFormat);

        public virtual ValueExpression DeserializeXmlValue(
            CSharpType valueType,
            ScopedApi<XElement> element,
            ScopedApi<ModelReaderWriterOptions> mrwOptionsParameter,
            SerializationFormat format)
                => MrwSerializationTypeDefinition.DeserializeXmlValueCore(valueType, element, mrwOptionsParameter, format);

        public virtual MethodBodyStatement SerializeXmlValue(
            CSharpType valueType,
            ValueExpression value,
            ScopedApi<XmlWriter> xmlWriter,
            ScopedApi<ModelReaderWriterOptions> mrwOptionsParameter,
            SerializationFormat format)
                => MrwSerializationTypeDefinition.SerializeXmlValueCore(valueType, value, xmlWriter, mrwOptionsParameter, format);

        protected override ModelProvider? CreateModelCore(InputModelType model) => new ScmModelProvider(model);

        protected override ModelFactoryProvider CreateModelFactoryCore(IEnumerable<InputModelType> models)
            => new ScmModelFactoryProvider(models);

        protected override CSharpType? CreateCSharpTypeCore(InputType inputType) => inputType switch
        {
            InputStreamingType streaming when streaming.StreamKind != InputStreamingType.SseStreamKind &&
                DiscriminatedUnionSerialization.RequiresEnvelope(streaming.ValueType) =>
                new CSharpType(typeof(IAsyncEnumerable<>), typeof(BinaryData)),
#pragma warning disable SCME0004
            InputModelType { IsFileType: true } => typeof(FileBinaryContent),
            InputPrimitiveType { IsFileType: true } => typeof(FileBinaryContent),
#pragma warning restore SCME0004
            _ => base.CreateCSharpTypeCore(inputType),
        };

        protected override ScmSerializationOptions? CreateSerializationOptionsCore(InputSerializationOptions inputSerializationOptions)
            => new(inputSerializationOptions);

        /// <inheritdoc/>
        protected override Type? CreateFrameworkType(string fullyQualifiedTypeName)
            // The base implementation falls back to Type.GetType, which only probes corlib and the assembly that
            // declares it (Microsoft.TypeSpec.Generator). System.ClientModel is referenced by this assembly instead,
            // so its types have to be resolved explicitly or they would be treated as non-framework types.
            => base.CreateFrameworkType(fullyQualifiedTypeName)
                ?? typeof(BinaryContent).Assembly.GetType(fullyQualifiedTypeName);
    }
}
