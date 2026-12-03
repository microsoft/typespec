// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ClientModel.Primitives;
using System.Text.Json;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Snippets
{
    internal static partial class ModelSerializationExtensionsSnippets
    {
        private const string WriteStringValueMethodName = "WriteStringValue";
        private const string WriteBase64StringValueMethodName = "WriteBase64StringValue";
        private const string WriteBase64UrlStringValueMethodName = "WriteBase64UrlStringValue";
        private const string WriteNumberValueMethodName = "WriteNumberValue";
        private const string WriteObjectValueMethodName = "WriteObjectValue";
        internal const string ShouldReadThroughProxyMethodName = "ShouldReadThroughProxy";
        internal const string GetUtf8BytesMethodName = "GetUtf8Bytes";
        internal const string ToXmlOptionsMethodName = "ToXmlOptions";
        private const string GetCharMethodName = "GetChar";
        private const string GetObjectMethodName = "GetObject";
        private const string GetBytesFromBase64MethodName = "GetBytesFromBase64";
        private const string GetDateTimeOffsetMethodName = "GetDateTimeOffset";
        private const string GetTimeSpanMethodName = "GetTimeSpan";
        private const string WireOptionsName = "WireOptions";
        private const string JsonDocumentOptionsName = "JsonDocumentOptions";
        private const string XmlWriterSettingsName = "XmlWriterSettings";

        public static readonly ScopedApi<ModelReaderWriterOptions> Wire = Static<ModelSerializationExtensionsDefinition>().Property(WireOptionsName).As<ModelReaderWriterOptions>();
        public static readonly ValueExpression JsonDocumentOptions = Static<ModelSerializationExtensionsDefinition>().Property(JsonDocumentOptionsName);
        public static readonly ValueExpression XmlWriterSettings = Static<ModelSerializationExtensionsDefinition>().Property(XmlWriterSettingsName);

        public static MethodBodyStatement WriteObjectValue(ScopedApi<Utf8JsonWriter> snippet, ScopedApi value, ValueExpression? options = null)
        {
            var parameters = options is null
                ? new ValueExpression[] { value }
                : new ValueExpression[] { value, options };
            return snippet.Invoke(WriteObjectValueMethodName, parameters, [value.Type], false).Terminate();
        }

        public static MethodBodyStatement WriteStringValue(ScopedApi<Utf8JsonWriter> snippet, ValueExpression value, string? format)
            => snippet.Invoke(WriteStringValueMethodName, [value, Literal(format)]).Terminate();

        public static MethodBodyStatement WriteNumberValue(ScopedApi<Utf8JsonWriter> snippet, ValueExpression value, string? format)
            => snippet.Invoke(WriteNumberValueMethodName, [value, Literal(format)]).Terminate();

        public static MethodBodyStatement WriteBase64StringValue(ScopedApi<Utf8JsonWriter> snippet, ValueExpression value, string? format)
            => snippet.Invoke(WriteBase64StringValueMethodName, [value, Literal(format)]).Terminate();

        public static MethodBodyStatement WriteBase64UrlStringValue(ScopedApi<Utf8JsonWriter> snippet, ValueExpression value)
            => snippet.Invoke(WriteBase64UrlStringValueMethodName, [value]).Terminate();

        public static ValueExpression GetObject(this ScopedApi<ModelSerializationExtensionsDefinition> provider, ScopedApi<JsonElement> element)
            => provider.Invoke(GetObjectMethodName, [element]);

        public static ValueExpression GetBytesFromBase64(this ScopedApi<ModelSerializationExtensionsDefinition> provider, ScopedApi<JsonElement> element, string? format)
            => provider.Invoke(GetBytesFromBase64MethodName, [element, Literal(format)]);

        public static ValueExpression GetDateTimeOffset(this ScopedApi<ModelSerializationExtensionsDefinition> provider, ScopedApi<JsonElement> element, string? format)
            => provider.Invoke(GetDateTimeOffsetMethodName, [element, Literal(format)]);

        public static ValueExpression GetTimeSpan(this ScopedApi<ModelSerializationExtensionsDefinition> provider, ScopedApi<JsonElement> element, string? format)
            => provider.Invoke(GetTimeSpanMethodName, [element, Literal(format)]);

        public static ValueExpression GetChar(this ScopedApi<ModelSerializationExtensionsDefinition> provider, ScopedApi<JsonElement> element)
            => provider.Invoke(GetCharMethodName, [element]);

        public static ScopedApi<bool> ShouldReadThroughProxy(this ScopedApi<ModelReaderWriterOptions> options, CSharpType modelType)
            => options.Invoke(ShouldReadThroughProxyMethodName, [ModelReaderWriterContextSnippets.Default], [modelType], false).As<bool>();

        public static ScopedApi<ModelReaderWriterOptions> ToWireOptions(ValueExpression clientOptions)
            => clientOptions.Invoke(ModelSerializationExtensionsDefinition.ToWireOptionsMethodName).As<ModelReaderWriterOptions>();
    }
}
