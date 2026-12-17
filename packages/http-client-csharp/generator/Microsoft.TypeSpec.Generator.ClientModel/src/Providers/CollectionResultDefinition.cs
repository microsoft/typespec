// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.ClientModel.Utilities;
using Microsoft.TypeSpec.Generator.EmitterRpc;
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
    public class CollectionResultDefinition : TypeProvider
    {
        protected bool IsAsync { get; }
        protected ClientProvider Client { get; }
        protected FieldProvider ClientField { get; }

        /// <summary>
        /// Gets the field holding the client's <see cref="ModelReaderWriterOptions"/>, or <c>null</c> when the client
        /// doesn't carry model proxies or the result doesn't read the page model.
        /// </summary>
        protected internal FieldProvider? ModelReaderWriterOptionsField { get; }

        protected InputOperation Operation { get; }
        protected InputPagingServiceMetadata Paging { get; }

        public string ScopeName { get; }

        protected internal FieldProvider? PageSizeField { get; }

        protected FieldProvider RequestOptionsField => _requestOptionsField ??= RequestFields
            .First(f => f.Name == RequestOptionsFieldName);
        private FieldProvider? _requestOptionsField;
        protected virtual string RequestOptionsFieldName => "_options";

        private IReadOnlyList<FieldProvider>? _requestFields;
        protected IReadOnlyList<FieldProvider> RequestFields
            => _requestFields ??= BuildRequestFields();

        private IReadOnlyList<ParameterProvider>? _createRequestParameters;
        private IReadOnlyList<ParameterProvider> CreateRequestParameters
            => _createRequestParameters ??= Client.RestClient.GetCreateRequestMethod(Operation).Signature.Parameters;

        private string? _createRequestMethodName;
        private string CreateRequestMethodName
            => _createRequestMethodName ??= Client.RestClient.GetCreateRequestMethod(Operation).Signature.Name;

        protected ModelProvider ResponseModel { get; }
        protected CSharpType ResponseModelType { get; }

        protected virtual CSharpType? ItemModelType { get; }
        protected FieldProvider? NextTokenField { get; }

        protected CSharpType NextPagePropertyType { get; }

        protected IReadOnlyList<string> NextPagePropertySegments { get; }

        protected InputResponseLocation? NextPageLocation { get; }

        private static readonly ParameterProvider PageParameter =
            new("page", FormattableStringHelpers.Empty, new CSharpType(typeof(ClientResult)));

        public CollectionResultDefinition(ClientProvider client, InputPagingServiceMethod serviceMethod, CSharpType? itemModelType, bool isAsync)
        {
            Client = client;
            ClientField = new FieldProvider(
                FieldModifiers.Private | FieldModifiers.ReadOnly,
                Client.Type,
                "_client",
                this);
            Operation = serviceMethod.Operation;
            Paging = serviceMethod.PagingMetadata;
            IsAsync = isAsync;
            ItemModelType = itemModelType;
            ScopeName = $"{Client.Name}.{Operation.Name.ToIdentifierName()}";

            var response = Operation.Responses.FirstOrDefault(r => !r.IsErrorResponse);
            ResponseModel = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel((InputModelType)response!.BodyType!)!;
            ResponseModelType = ResponseModel.Type;

            // The page size request parameter will always correspond to the last segment. We do not currently support
            // nested page size parameters that are not HTTP parameters, i.e. just a property in a body.
            // TODO https://github.com/microsoft/typespec/issues/9069
            var pageSize = Paging.PageSizeParameterSegments.LastOrDefault();

            foreach (var field in RequestFields)
            {
                if (string.Equals(field.AsParameter.Name, Paging.ContinuationToken?.Parameter.Name, StringComparison.OrdinalIgnoreCase))
                {
                    NextTokenField = field;
                }

                if (string.Equals(field.AsParameter.Name, pageSize, StringComparison.OrdinalIgnoreCase))
                {
                    PageSizeField = field;
                }
            }

            NextPageLocation = Paging.NextLink?.ResponseLocation ?? Paging.ContinuationToken?.ResponseLocation;
            NextPagePropertySegments = Paging.NextLink?.ResponseSegments ?? Paging.ContinuationToken?.ResponseSegments ?? [];

            // Results read the page model to get its items, or the next link or continuation token from the body. Protocol
            // results with a single page, or with the next page in a header, never read it, so they don't take the options.
            ModelReaderWriterOptionsField = Client.ModelReaderWriterOptionsField != null
                && (itemModelType != null || NextPageLocation == InputResponseLocation.Body)
                && MrwSerializationTypeDefinition.HasConversion(ResponseModelType, ScmCodeModelGenerator.Instance.TypeFactory.RootOutputModels)
                ? new FieldProvider(
                    FieldModifiers.Private | FieldModifiers.ReadOnly,
                    typeof(ModelReaderWriterOptions),
                    "_modelReaderWriterOptions",
                    this)
                : null;

            NextPagePropertyType = GetNextPagePropertyType();

            if (Paging.ItemPropertySegments.Count == 0)
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.MissingItemsProperty,
                    "No property was marked as the paging items property",
                    Operation.CrossLanguageDefinitionId,
                    EmitterDiagnosticSeverity.Error);
            }
        }

        private IReadOnlyList<FieldProvider> BuildRequestFields()
        {
            var fields = new List<FieldProvider>();
            for (int paramIndex = 0; paramIndex < CreateRequestParameters.Count; paramIndex++)
            {
                var parameter = CreateRequestParameters[paramIndex];
                var field = new FieldProvider(
                    FieldModifiers.Private | FieldModifiers.ReadOnly,
                    parameter.Type,
                    $"_{parameter.Name.ToVariableName()}",
                    this);
                fields.Add(field);
            }

            return fields;
        }

        private CSharpType GetNextPagePropertyType()
        {
            if (NextPageLocation != InputResponseLocation.Body)
            {
                return typeof(string);
            }

            TypeProvider model = ResponseModel;
            PropertyProvider? property = null;
            for (int i = 0; i < NextPagePropertySegments.Count; i++)
            {
                property = FindPropertyInModelHierarchy(model, NextPagePropertySegments[i]);

                if (i < NextPagePropertySegments.Count - 1)
                {
                    model = ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap[property.Type]!;
                }
            }

            return property!.Type;
        }

        /// <summary>
        /// Searches for a property with the specified serialized name in the model and its base models.
        /// </summary>
        private PropertyProvider FindPropertyInModelHierarchy(TypeProvider model, string serializedName)
        {
            // First, try to find the property in the current model
            var property = model.Properties.FirstOrDefault(p => p.WireInfo?.SerializedName == serializedName);
            if (property != null)
            {
                return property;
            }

            // If not found, search in the base model hierarchy
            if (model is ModelProvider modelProvider && modelProvider.BaseModelProvider != null)
            {
                return FindPropertyInModelHierarchy(modelProvider.BaseModelProvider, serializedName);
            }

            // If not found anywhere, throw an exception with a helpful message
            throw new InvalidOperationException(
                $"Property with serialized name '{serializedName}' not found in model '{model.Name}' or its base models.");
        }

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", $"{Client.Name}.Collections.cs");

        protected override TypeProvider BuildDeclaringTypeProvider() => Client;

        protected override bool IsRootedByDeclaringType => false;

        protected override string BuildNamespace() => Client.Type.Namespace;

        protected override SuppressionStatement[] BuildDisabledFileWarnings()
            => ExperimentalApiHelpers.GetReferenceSuppressions(ItemModelType);

        protected override string BuildName()
        {
            var operations = Client.InputClient.Methods.OfType<InputPagingServiceMethod>().Select(m => m.Operation).Distinct().ToArray();
            var name = GetName(Operation, IsAsync);
            // Reading Client.Methods here would recursively build the paging helpers.
            var reservedNames = Client.InputClient.Methods
                .SelectMany(m => new[] { m.Name, $"{m.Name}Async" })
                .Concat(Client.Fields.Select(f => f.Name))
                .Concat(Client.Properties.Select(p => p.Name))
                .ToHashSet(StringComparer.Ordinal);
            reservedNames.Add(Client.Name);
            if (Client.CustomCodeView is { } customCodeView)
            {
                var customType = ScmCodeModelGenerator.Instance.SourceInputModel.Customization?
                    .GetTypeByMetadataName(customCodeView.Type.FullyQualifiedName.TrimStart('.'));
                reservedNames.UnionWith(customType?.GetMembers().Select(m => m.Name) ?? []);
            }

            // Allocate in input operation order, skipping client members and previously assigned helpers.
            var candidate = name;
            var suffix = 2;
            foreach (var operation in operations)
            {
                foreach (var isAsync in new[] { false, true })
                {
                    if (GetName(operation, isAsync) != name)
                    {
                        continue;
                    }

                    while (!reservedNames.Add(candidate))
                    {
                        candidate = $"{name}{suffix++}";
                    }

                    if (operation == Operation && isAsync == IsAsync)
                    {
                        return candidate;
                    }
                }
            }

            return name;
        }

        private string GetName(InputOperation operation, bool isAsync)
            => $"{operation.Name.ToIdentifierName()}{(isAsync ? "Async" : "")}CollectionResult{(ItemModelType == null ? "" : "OfT")}";

        protected override TypeSignatureModifiers BuildDeclarationModifiers()
            => TypeSignatureModifiers.Internal | TypeSignatureModifiers.Partial | TypeSignatureModifiers.Class;

        protected override IReadOnlyList<CSharpType> BuildBodyDependencyTypes()
        {
            var dependencies = new List<CSharpType> { Client.Type, ResponseModelType, NextPagePropertyType };
            if (ItemModelType != null)
            {
                dependencies.Add(ItemModelType);
            }

            foreach (var field in RequestFields)
            {
                dependencies.Add(field.Type);
            }

            return dependencies;
        }

        protected override FieldProvider[] BuildFields()
            => ModelReaderWriterOptionsField != null
                ? [ClientField, ModelReaderWriterOptionsField, .. RequestFields]
                : [ClientField, .. RequestFields];

        protected override CSharpType[] BuildImplements() =>
         (_modelType: ItemModelType, IsAsync) switch
         {
             (null, true) => [new CSharpType(typeof(AsyncCollectionResult))],
             (null, false) => [new CSharpType(typeof(CollectionResult))],
             (_, true) => [new CSharpType(typeof(AsyncCollectionResult<>), ItemModelType)],
             (_, false) => [new CSharpType(typeof(CollectionResult<>), ItemModelType)],
         };

        protected override ConstructorProvider[] BuildConstructors()
        {
            var clientParameter = new ParameterProvider(
                "client",
                $"The {Client.Type.Name} client used to send requests.",
                Client.Type);
            // The options come last and are optional, so code that constructs the collection result without them still compiles
            // and reads the pages with the shared wire options.
            var modelReaderWriterOptionsParameter = ModelReaderWriterOptionsField != null
                ? new ParameterProvider(
                    "modelReaderWriterOptions",
                    $"The options used to read the pages, including the model proxies configured on the client options.",
                    typeof(ModelReaderWriterOptions),
                    defaultValue: Null)
                : null;
            return
            [
                new ConstructorProvider(
                    new ConstructorSignature(
                        Type,
                        $"Initializes a new instance of {Name}, which is used to iterate over the pages of a collection.",
                        MethodSignatureModifiers.Public,
                        modelReaderWriterOptionsParameter != null
                            ? [clientParameter, .. CreateRequestParameters, modelReaderWriterOptionsParameter]
                            : [clientParameter, .. CreateRequestParameters]),
                    BuildConstructorBody(clientParameter, modelReaderWriterOptionsParameter),
                    this)
            ];
        }

        private ValueExpression GetPropertyExpression(IReadOnlyList<string> segments, ValueExpression response)
        {
            return BuildGetPropertyExpression(segments, ToResponseModel(response));
        }

        // Pages, including their next link or continuation token, are read through the client's proxies, so a proxy that
        // adapts the page model also drives paging; FromClientResult falls back to the model's deserializer when none apply.
        // Clients whose pipeline doesn't carry model proxies, and response models without a generated FromClientResult,
        // keep the cast operator.
        private ValueExpression ToResponseModel(ValueExpression response)
        {
            if (ModelReaderWriterOptionsField != null)
            {
                return Static(ResponseModelType).Invoke(MrwSerializationTypeDefinition.FromResponseMethodName, [response, ModelReaderWriterOptionsField]);
            }

            return response.CastTo(ResponseModelType);
        }

        protected ValueExpression BuildGetPropertyExpression(IReadOnlyList<string> segments, ValueExpression responseModel)
        {
            return ResponseModel.GetPropertyExpression(responseModel, segments);
        }

        private MethodBodyStatement[] BuildConstructorBody(ParameterProvider clientParameter, ParameterProvider? modelReaderWriterOptionsParameter)
        {
            var statements = new List<MethodBodyStatement>(CreateRequestParameters.Count + 2);

            statements.Add(ClientField.Assign(clientParameter).Terminate());
            if (ModelReaderWriterOptionsField != null && modelReaderWriterOptionsParameter != null)
            {
                statements.Add(ModelReaderWriterOptionsField.Assign(modelReaderWriterOptionsParameter.NullCoalesce(ModelSerializationExtensionsSnippets.Wire)).Terminate());
            }

            for (int parameterNumber = 0; parameterNumber < CreateRequestParameters.Count; parameterNumber++)
            {
                var parameter = CreateRequestParameters[parameterNumber];
                var field = RequestFields[parameterNumber];
                statements.Add(field.Assign(parameter).Terminate());
            }
            return statements.ToArray();
        }

        /// <summary>
        /// The name of the method that retrieves the next response, e.g. "GetNextResponse" or "GetNextResponseAsync".
        /// </summary>
        public string GetNextResponseMethodName => IsAsync ? "GetNextResponseAsync" : "GetNextResponse";

        protected override MethodProvider[] BuildMethods()
        {
            MethodBodyStatement[] getRawPagesMethodBody = (Paging.NextLink, Paging.ContinuationToken) switch
            {
                (null, null) => BuildGetRawPagesForSingle(),
                (not null, _) => BuildGetRawPagesForNextLink(),
                (_, not null) => BuildGetRawPagesForContinuationToken()
            };

            var methods = new List<MethodProvider>
            {
                new MethodProvider(
                    new MethodSignature(IsAsync ?
                            nameof(AsyncCollectionResult.GetRawPagesAsync) :
                            nameof(CollectionResult.GetRawPages),
                        $"Gets the raw pages of the collection.",
                        IsAsync ?
                            MethodSignatureModifiers.Public | MethodSignatureModifiers.Async | MethodSignatureModifiers.Override :
                            MethodSignatureModifiers.Public | MethodSignatureModifiers.Override,
                        new CSharpType(IsAsync ?
                            typeof(IAsyncEnumerable<>) :
                            typeof(IEnumerable<>),
                            typeof(ClientResult)),
                        $"The raw pages of the collection.",
                        []),
                    getRawPagesMethodBody,
                    this),

                new MethodProvider(
                    new MethodSignature(nameof(CollectionResult.GetContinuationToken),
                        $"Gets the continuation token from the specified page.",
                        MethodSignatureModifiers.Public | MethodSignatureModifiers.Override,
                        new CSharpType(typeof(ContinuationToken)),
                        $"The continuation token for the specified page.",
                        [PageParameter]),
                    BuildGetContinuationToken(),
                    this)
            };

            if (ItemModelType != null)
            {
                methods.Add(new MethodProvider(
                                new MethodSignature(IsAsync ? "GetValuesFromPageAsync" : "GetValuesFromPage",
                                $"Gets the values from the specified page.",
                                IsAsync ?
                                    MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override | MethodSignatureModifiers.Async :
                                    MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override,
                                IsAsync ?
                                    new CSharpType(typeof(IAsyncEnumerable<>), ItemModelType) :
                                    new CSharpType(typeof(IEnumerable<>), ItemModelType),
                                $"The values from the specified page.",
                                [PageParameter]),
                        BuildGetValuesFromPages(),
                        this));
            }

            methods.Add(BuildGetNextResponseMethod());

            foreach (var method in methods)
            {
                method.Update(suppressions: ExperimentalApiHelpers.MergeSuppressions(
                    method.Suppressions,
                    ExperimentalApiHelpers.GetOperationSuppressions(Operation),
                    ExperimentalApiHelpers.GetReferenceSuppressions(Client.Type),
                    ExperimentalApiHelpers.GetReferenceSuppressions(ResponseModelType),
                    ResponseModel.CanonicalView.Properties.SelectMany(ExperimentalApiHelpers.GetMemberSuppressions)));
            }
            return methods.ToArray();
        }

        private MethodProvider BuildGetNextResponseMethod()
        {
            var messageParameter = new ParameterProvider(
                "message",
                $"The pipeline message containing the request to send.",
                ScmCodeModelGenerator.Instance.TypeFactory.HttpMessageApi.HttpMessageType);

            var signature = new MethodSignature(
                GetNextResponseMethodName,
                $"Sends the request in the pipeline message and returns the response.",
                IsAsync ? MethodSignatureModifiers.Private | MethodSignatureModifiers.Async : MethodSignatureModifiers.Private,
                IsAsync
                    ? new CSharpType(typeof(ValueTask<>), typeof(ClientResult))
                    : new CSharpType(typeof(ClientResult)),
                null,
                [messageParameter]);

            var processMessageExpression = ScmCodeModelGenerator.Instance.TypeFactory.ClientResponseApi.ToExpression().FromResponse(
                ClientField.Property("Pipeline").ToApi<ClientPipelineApi>().ProcessMessage(
                    messageParameter.ToApi<HttpMessageApi>(),
                    RequestOptionsField.AsValueExpression.ToApi<HttpRequestOptionsApi>(),
                    IsAsync)).ToApi<ClientResponseApi>();

            return new MethodProvider(
                signature,
                Return(processMessageExpression),
                this);
        }

        private MethodBodyStatement[] BuildGetValuesFromPages()
        {
            var items = GetPropertyExpression(Paging.ItemPropertySegments, PageParameter.AsVariable());
            return
            IsAsync ?
                [
                    new ForEachStatement(ItemModelType!, "item", items, false, out var item)
                    {
                        YieldReturn(item),
                        Static(typeof(Task)).Invoke("Yield", [], [], callAsAsync: true, addConfigureAwaitFalse: false).Terminate()
                    }
                ] :
                [
                    Return(items)
                ];
        }

        private MethodBodyStatement[] BuildGetContinuationToken()
        {
            // Simply return null if no continuation token or next link were defined.
            if (Paging.ContinuationToken == null && Paging.NextLink == null)
            {
                return [Return(Null)];
            }

            CSharpType nextPageType = Paging.NextLink != null
                ? NextPagePropertyType
                : NextTokenField!.Type;
            var nextPageVariable = new VariableExpression(nextPageType, "nextPage");
            var nextPagePropertySegments = Paging.NextLink?.ResponseSegments ?? Paging.ContinuationToken?.ResponseSegments;
            switch (NextPageLocation)
            {
                case InputResponseLocation.Body:
                    var resultExpression = GetPropertyExpression(nextPagePropertySegments!, PageParameter.AsVariable());

                    var ifElseStatement = nextPageType.Equals(typeof(Uri))
                        ? new IfElseStatement(new IfStatement(nextPageVariable.NotEqual(Null))
                            {
                                Return(Static(typeof(ContinuationToken))
                                .Invoke("FromBytes", BinaryDataSnippets.FromString(
                                    new TernaryConditionalExpression(
                                        nextPageVariable.Property(nameof(Uri.IsAbsoluteUri)),
                                        nextPageVariable.Property(nameof(Uri.AbsoluteUri)),
                                        nextPageVariable.Property(nameof(Uri.OriginalString))))))
                            },
                            Return(Null))
                        : new IfElseStatement(new IfStatement(Not(Static<string>().Invoke(nameof(string.IsNullOrEmpty), nextPageVariable)))
                            {
                                Return(Static(typeof(ContinuationToken))
                                .Invoke("FromBytes", BinaryDataSnippets.FromString(nextPageVariable)))
                            },
                            Return(Null));

                    return
                    [
                        Declare(nextPageVariable, resultExpression),
                        ifElseStatement
                    ];
                case InputResponseLocation.Header:
                    return
                    [
                        new IfElseStatement(
                            new IfStatement(PageParameter.ToApi<ClientResponseApi>().GetRawResponse()
                                .TryGetHeader(nextPagePropertySegments![0], out var nextLinkHeader)
                                .And(Not(Static<string>().Invoke(nameof(string.IsNullOrEmpty), nextLinkHeader!))))
                            {
                                Return(Static(typeof(ContinuationToken)).Invoke("FromBytes", BinaryDataSnippets.FromString(nextLinkHeader!)))
                            },
                            Return(Null))
                    ];
                default:
                    // Invalid location is logged by the emitter.
                    return [];
            }
        }

        private MethodBodyStatement[] BuildGetRawPagesForNextLink()
        {
            var nextPageVariable = new VariableExpression(typeof(Uri), "nextPageUri");
            return
            [
                // Declare the initial request message
                Declare(
                    "message",
                    InvokeCreateInitialRequest(),
                    out ScopedApi<PipelineMessage> message),

                // Declare nextPageUri variable
                Declare(nextPageVariable, Null.As<Uri>()),

                // Generate the while loop
                new WhileStatement(True)
                {
                    Declare(
                        "result",
                        This.Invoke(GetNextResponseMethodName, [message], IsAsync).ToApi<ClientResponseApi>(),
                        out ClientResponseApi result),

                    // Yield return result
                    YieldReturn(result),
                    MethodBodyStatement.EmptyLine,

                    // Assign nextLinkUri from the result and check if it is null
                    AssignAndCheckNextPageVariable(result, ToResponseModel(result), nextPageVariable),

                    // Update message for next iteration
                    message.Assign(InvokeCreateRequestForNextLink(nextPageVariable)).Terminate()
                }
            ];
        }

        private MethodBodyStatement[] BuildGetRawPagesForContinuationToken()
        {
            var nextTokenVariable = new VariableExpression(NextTokenField!.Type, "nextToken");
            return
            [
                // Declare the initial request message
                Declare(
                    "message",
                    InvokeCreateRequestForContinuationToken(NextTokenField!),
                    out ScopedApi<PipelineMessage> message),

                // Declare nextToken variable
                Declare(nextTokenVariable, Null),

                // Generate the while loop
                new WhileStatement(True)
                {
                    Declare(
                        "result",
                        This.Invoke(GetNextResponseMethodName, [message], IsAsync).ToApi<ClientResponseApi>(),
                        out ClientResponseApi result),

                    // Yield return result
                    YieldReturn(result),
                    MethodBodyStatement.EmptyLine,

                    // Assign nextLinkUri from the result and check if it is null
                    AssignAndCheckNextPageVariable(result, ToResponseModel(result), nextTokenVariable),

                    // Update message for next iteration
                    message.Assign(InvokeCreateRequestForContinuationToken(nextTokenVariable)).Terminate()
                }
            ];
        }

        private MethodBodyStatement[] BuildGetRawPagesForSingle()
        {
            var pipelineMessageDeclaration = Declare(
                    "message",
                    InvokeCreateInitialRequest(),
                    out ScopedApi<PipelineMessage> m);
            var result = This.Invoke(GetNextResponseMethodName, [m], IsAsync).ToApi<ClientResponseApi>();
            return
            [
                pipelineMessageDeclaration,
                // Yield return result
                YieldReturn(result),
            ];
        }

        protected MethodBodyStatement[] AssignAndCheckNextPageVariable(ClientResponseApi result, ValueExpression responseModel, VariableExpression nextPage)
        {
            switch (NextPageLocation)
            {
                case InputResponseLocation.Body:
                    var resultExpression = BuildGetPropertyExpression(NextPagePropertySegments, responseModel);
                    if (Paging.ContinuationToken != null || NextPagePropertyType.Equals(typeof(Uri)))
                    {
                        IfStatement condition = NextPagePropertyType.Equals(typeof(Uri))
                            ? new IfStatement(nextPage.Equal(Null))
                            : new IfStatement(Static<string>().Invoke(nameof(string.IsNullOrEmpty), nextPage));
                        condition.Add(YieldBreak());

                        return
                        [
                            nextPage.Assign(resultExpression).Terminate(),
                            condition,
                        ];
                    }

                    return
                    [
                        Declare("nextPageString", resultExpression.As<string>(), out ScopedApi<string> nextPageString),
                        new IfStatement(Static<string>().Invoke(nameof(string.IsNullOrEmpty), nextPageString))
                        {
                            YieldBreak()
                        },
                        nextPage.Assign(New.Instance<Uri>(nextPageString, FrameworkEnumValue(UriKind.RelativeOrAbsolute))).Terminate()
                    ];
                case InputResponseLocation.Header:
                    return
                        [
                            new IfElseStatement(
                                new IfStatement(result.GetRawResponse().TryGetHeader(NextPagePropertySegments[0], out var nextLinkHeader)
                                    .And(Not(Static<string>().Invoke(nameof(string.IsNullOrEmpty), nextLinkHeader!))))
                                {
                                        nextPage.Type.Equals(typeof(Uri)) ?
                                            nextPage.Assign(New.Instance<Uri>(nextLinkHeader!, FrameworkEnumValue(UriKind.RelativeOrAbsolute))).Terminate() :
                                            nextPage.Assign(nextLinkHeader!).Terminate(),
                                },
                                YieldBreak())
                        ];
                default:
                    // Invalid location is logged by the emitter.
                    return [];
            }
        }

        private ScopedApi<PipelineMessage> InvokeCreateRequestForNextLink(ValueExpression nextPageUri)
        {
            var createNextLinkRequestMethod =
                Client.RestClient.GetCreateNextLinkRequestMethod(Operation);
            var arguments = createNextLinkRequestMethod.Signature.Parameters
                .Skip(1)
                .Select(parameter => GetRequestField(parameter).AsValueExpression);
            return ClientField.Invoke(
                    createNextLinkRequestMethod.Signature.Name,
                    [nextPageUri, .. arguments])
                .As<PipelineMessage>();
        }

        private FieldProvider GetRequestField(ParameterProvider parameter)
        {
            for (int i = 0; i < CreateRequestParameters.Count; i++)
            {
                var createRequestParameter = CreateRequestParameters[i];
                if (parameter.InputParameter is { } inputParameter)
                {
                    if (ReferenceEquals(inputParameter, createRequestParameter.InputParameter) ||
                        createRequestParameter.InputParameter is { } createRequestInputParameter &&
                        string.Equals(inputParameter.OriginalName, createRequestInputParameter.OriginalName, StringComparison.Ordinal))
                    {
                        return RequestFields[i];
                    }
                }
                else if (createRequestParameter.InputParameter is null &&
                    string.Equals(parameter.Name, createRequestParameter.Name, StringComparison.Ordinal))
                {
                    return RequestFields[i];
                }
            }

            throw new InvalidOperationException($"No initial request field matches next-link parameter '{parameter.Name}'.");
        }

        private ScopedApi<PipelineMessage> InvokeCreateRequestForContinuationToken(ValueExpression nextToken)
        {
            // Replace the nextToken field with the nextToken variable
            var arguments = RequestFields.Select(f => f.Name.Equals(NextTokenField?.Name) == true ? nextToken : f.AsValueExpression);

            return ClientField.Invoke(CreateRequestMethodName, arguments).As<PipelineMessage>();
        }

        private ScopedApi<PipelineMessage> InvokeCreateInitialRequest()
        {
            ValueExpression[] arguments = [.. RequestFields.Select(f => f.AsValueExpression)];

            return ClientField.Invoke(CreateRequestMethodName, arguments).As<PipelineMessage>();
        }

        public override void Reset()
        {
            base.Reset();
            _requestFields = null;
            _createRequestParameters = null;
            _createRequestMethodName = null;
            _requestOptionsField = null;
        }
    }
}
