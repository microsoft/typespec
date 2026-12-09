// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.TypeSpec.Generator.ClientModel.Primitives;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.ClientModel.Utilities;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    /// <summary>
    /// Conversions that generated clients use instead of the cast operators so that the model proxies configured on the
    /// client options apply to request bodies and responses. The cast operators can't take the client's options.
    /// </summary>
    public partial class MrwSerializationTypeDefinition
    {
        internal static string ToRequestContentMethodName
            => $"To{ScmCodeModelGenerator.Instance.TypeFactory.RequestContentApi.RequestContentType.Name}";

        internal static string FromResponseMethodName
            => $"From{ScmCodeModelGenerator.Instance.TypeFactory.ClientResponseApi.ClientResponseType.Name}";

        internal static bool HasRequestContentConversion(CSharpType type)
            => GetModelSerialization(type)?.GeneratesRequestContentConversion == true;

        internal static bool HasResponseConversion(CSharpType type)
            => GetModelSerialization(type)?.GeneratesResponseConversion == true;

        private static MrwSerializationTypeDefinition? GetModelSerialization(CSharpType type)
        {
            if (!ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsSupportsModelProxies
                || !ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.TryGetValue(type, out var provider)
                || provider is not ModelProvider || provider is SystemObjectModelProvider)
            {
                return null;
            }

            return provider.SerializationProviders.OfType<MrwSerializationTypeDefinition>().FirstOrDefault();
        }

        private bool GeneratesRequestContentConversion
            => !_inputModel.IsUnknownDiscriminatorModel && ScmCodeModelGenerator.Instance.TypeFactory.RootInputModels.Contains(_inputModel);

        private bool GeneratesResponseConversion
            => !_inputModel.IsUnknownDiscriminatorModel && ScmCodeModelGenerator.Instance.TypeFactory.RootOutputModels.Contains(_inputModel);

        // internal virtual BinaryContent ToBinaryContent(ModelReaderWriterOptions options) => BinaryContent.Create(this, options);
        // Derived models that also generate the conversion override it.
        private MethodProvider BuildToRequestContentWithOptionsMethod()
        {
            var requestContentType = ScmCodeModelGenerator.Instance.TypeFactory.RequestContentApi.RequestContentType;
            var optionsParameter = new ParameterProvider(
                "options",
                $"The options used to write the model, including the registered model proxies.",
                typeof(ModelReaderWriterOptions));
            var modifiers = MethodSignatureModifiers.Internal;
            if (OverridesBaseRequestContentConversion)
            {
                modifiers |= MethodSignatureModifiers.Override;
            }
            else
            {
                // A customized base model can declare the conversion without it being virtual; hide it explicitly.
                if (BaseRequestContentConversion != null)
                {
                    modifiers |= MethodSignatureModifiers.New;
                }
                if (HasDerivedRequestContentConversion)
                {
                    modifiers |= MethodSignatureModifiers.Virtual;
                }
            }

            return new MethodProvider(
                new MethodSignature(
                    ToRequestContentMethodName,
                    FormattableStringHelpers.FromString($"Converts the model to {requestContentType.Name} using the specified options."),
                    modifiers,
                    requestContentType,
                    null,
                    [optionsParameter]),
                Return(RequestContentApiSnippets.Create(This, optionsParameter.As<ModelReaderWriterOptions>())),
                this);
        }

        // The nearest base model that generates ToBinaryContent(ModelReaderWriterOptions), if any.
        private MrwSerializationTypeDefinition? BaseRequestContentConversion
            => _model.BaseModelProvider == null
                ? null
                : EnumerateBaseModelProviders()
                    .Select(baseModel => baseModel.SerializationProviders.OfType<MrwSerializationTypeDefinition>().FirstOrDefault())
                    .FirstOrDefault(serialization => serialization?.GeneratesRequestContentConversion == true);

        private bool OverridesBaseRequestContentConversion
            => BaseRequestContentConversion?.DeclaresVirtualRequestContentConversion == true;

        // Whether this model's conversion is virtual or overrides a virtual one, so derived models can override it.
        private bool DeclaresVirtualRequestContentConversion
            => GeneratesRequestContentConversion && (OverridesBaseRequestContentConversion || HasDerivedRequestContentConversion);

        // Whether a model derived from this one also generates the conversion, so this one must be virtual.
        private bool HasDerivedRequestContentConversion
        {
            get
            {
                var visited = new HashSet<ModelProvider> { _model };
                var pending = new Stack<ModelProvider>(_model.DerivedModels);
                while (pending.Count > 0)
                {
                    var derived = pending.Pop();
                    if (!visited.Add(derived))
                    {
                        continue;
                    }
                    if (derived.SerializationProviders.OfType<MrwSerializationTypeDefinition>().Any(serialization => serialization.GeneratesRequestContentConversion))
                    {
                        return true;
                    }
                    foreach (var next in derived.DerivedModels)
                    {
                        pending.Push(next);
                    }
                }
                return false;
            }
        }

        // internal static T FromClientResult(ClientResult result, ModelReaderWriterOptions options)
        // Reads through ModelReaderWriter when proxies apply; otherwise it matches the explicit cast operator, but passes
        // the options to the deserializer so nested models still honor the proxies.
        private MethodProvider GetFromClientResultWithOptionsMethod(bool supportsJson, bool supportsXml)
        {
            var clientResponseApi = ScmCodeModelGenerator.Instance.TypeFactory.ClientResponseApi;
            var result = new ParameterProvider(
                clientResponseApi.ResponseParameterName,
                $"The {clientResponseApi.ClientResponseType:C} to deserialize the {Type:C} from.",
                clientResponseApi.ClientResponseType);
            var optionsParameter = new ParameterProvider(
                "options",
                $"The options used to read the model, including the registered model proxies.",
                typeof(ModelReaderWriterOptions));
            var options = optionsParameter.As<ModelReaderWriterOptions>();

            var modifiers = MethodSignatureModifiers.Internal | MethodSignatureModifiers.Static;
            if (AnyBaseModelSerialization(serialization => serialization.GeneratesResponseConversion))
            {
                modifiers |= MethodSignatureModifiers.New;
            }

            // PipelineResponse response = result.GetRawResponse();
            var response = result.ToApi<ClientResponseApi>();
            var httpResponse = result.ToApi<HttpResponseApi>();
            MethodBodyStatement responseDeclaration = MethodBodyStatement.Empty;
            if (response.Original != response.GetRawResponse().Original)
            {
                responseDeclaration = Declare("response", ScmCodeModelGenerator.Instance.TypeFactory.HttpResponseApi.HttpResponseType, response.GetRawResponse(), out var responseVar);
                response = responseVar.ToApi<ClientResponseApi>();
                httpResponse = responseVar.ToApi<HttpResponseApi>();
            }
            var content = response.Property(nameof(HttpResponseApi.Content)).As<BinaryData>();

            MethodBodyStatement[] body;
            // bool isJson = response.Headers.TryGetValue("Content-Type", out string value) && value.StartsWith("application/json", ...);
            ScopedApi<bool>? tryGetContentType = null;
            ScopedApi<string>? contentType = null;
            if (supportsJson && supportsXml)
            {
                tryGetContentType = httpResponse.TryGetHeader(ContentTypeHeader, out contentType);
            }
            if (tryGetContentType != null && contentType != null)
            {
                var isJson = tryGetContentType.And(contentType.StartsWith(Literal("application/json"), StringComparison.OrdinalIgnoreCase));
                var isJsonDeclaration = Declare("isJson", typeof(bool), isJson, out var isJsonVariable);
                body =
                [
                    responseDeclaration,
                    isJsonDeclaration,
                    MethodBodyStatement.EmptyLine,
                    ReadThroughProxy(content, options, new TernaryConditionalExpression(isJsonVariable, options, options.ToXmlOptions())),
                    MethodBodyStatement.EmptyLine,
                    new IfStatement(isJsonVariable) { BuildJsonFromClientResultBody(content, options) },
                    MethodBodyStatement.EmptyLine,
                    .. BuildXmlFromClientResultBody(response, options)
                ];
            }
            else if (supportsXml)
            {
                if (tryGetContentType != null)
                {
                    ReportContentTypeHeaderUnavailable($"{Type.Name}.{FromResponseMethodName}");
                }
                body = [responseDeclaration, ReadThroughProxy(content, options, supportsJson ? options.ToXmlOptions() : options), .. BuildXmlFromClientResultBody(response, options)];
            }
            else
            {
                body = [responseDeclaration, ReadThroughProxy(content, options, options), .. BuildJsonFromClientResultBody(content, options)];
            }

            return new MethodProvider(
                new MethodSignature(FromResponseMethodName, null, modifiers, Type, null, [result, optionsParameter]),
                body,
                this);
        }

        private MethodBodyStatement[] BuildJsonFromClientResultBody(ScopedApi<BinaryData> content, ScopedApi<ModelReaderWriterOptions> options)
        {
            if (_model is ScmModelProvider { IsDynamicModel: true })
            {
                return
                [
                    Declare("data", typeof(BinaryData), content, out var data),
                    UsingDeclare("document", typeof(JsonDocument), data.As<BinaryData>().Parse(ModelSerializationExtensionsSnippets.JsonDocumentOptions), out var dynamicDocument),
                    Return(GetDeserializationMethodInvocationForType(_model, dynamicDocument.As<JsonDocument>().RootElement(), data, options))
                ];
            }

            return
            [
                UsingDeclare("document", typeof(JsonDocument), content.Parse(ModelSerializationExtensionsSnippets.JsonDocumentOptions), out var document),
                Return(GetDeserializationMethodInvocationForType(_model, document.As<JsonDocument>().RootElement(), null, options))
            ];
        }

        private MethodBodyStatement[] BuildXmlFromClientResultBody(ClientResponseApi response, ScopedApi<ModelReaderWriterOptions> options)
            =>
            [
                UsingDeclare("stream", typeof(Stream), response.Property(nameof(HttpResponseApi.ContentStream)), out var stream),
                new IfStatement(stream.Equal(Null)) { Return(Default) },
                MethodBodyStatement.EmptyLine,
                Return(GetDeserializationMethodInvocationForType(_model, XElementSnippets.Load(stream.As<Stream>(), XmlLinqSnippets.PreserveWhitespace), null, options))
            ];

        // if (options.ShouldReadThroughProxy<T>(Context.Default)) { return ModelReaderWriter.Read<T>(content, readOptions, Context.Default); }
        private MethodBodyStatement ReadThroughProxy(
            ScopedApi<BinaryData> content,
            ScopedApi<ModelReaderWriterOptions> options,
            ValueExpression readOptions)
            => new IfStatement(options.ShouldReadThroughProxy(Type))
            {
                Return(ModelReaderWriterSnippets.Read(Type, content, readOptions))
            };

        // A model that supports JSON and XML picks the format from the response's Content-Type header. When the response API
        // can't provide the header value, the conversion can only read XML, which the reported error flags.
        private void ReportContentTypeHeaderUnavailable(string conversionName)
            => ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                DiagnosticCodes.ContentTypeHeaderUnavailable,
                $"{conversionName} reads responses as XML because the response API doesn't provide the Content-Type header value.",
                _inputModel.CrossLanguageDefinitionId,
                EmitterDiagnosticSeverity.Error);

        // FromClientResult is static, so it can't be overridden. A derived model needs its own to read through the proxies
        // registered for its type, and its conversion has the same parameters as its base model's, so it must declare it
        // with "new"; otherwise the compiler warns that it hides the inherited member (CS0108).
        private bool AnyBaseModelSerialization(Func<MrwSerializationTypeDefinition, bool> predicate)
            => _model.BaseModelProvider != null
                && EnumerateBaseModelProviders().Any(baseModel => baseModel.SerializationProviders.OfType<MrwSerializationTypeDefinition>().Any(predicate));
    }
}
