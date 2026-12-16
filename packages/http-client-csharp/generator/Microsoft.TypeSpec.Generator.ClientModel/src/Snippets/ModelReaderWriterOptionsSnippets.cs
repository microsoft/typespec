// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ClientModel.Primitives;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using static Microsoft.TypeSpec.Generator.ClientModel.Snippets.ModelSerializationExtensionsSnippets;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Snippets
{
    public static class ModelReaderWriterOptionsSnippets
    {
        public static ValueExpression Format(this ScopedApi<ModelReaderWriterOptions> mrwOptions) => mrwOptions.Property(nameof(ModelReaderWriterOptions.Format));
#pragma warning disable SCME0007 // Model proxies are evaluation-only.
        public static ValueExpression ResolveProxy(this ScopedApi<ModelReaderWriterOptions> mrwOptions, ValueExpression model)
            => mrwOptions.Invoke(nameof(ModelReaderWriterOptions.ResolveProxy), model);

        // options.ResolveProxy<T>(model), for a model whose base models make the persistable type it implements ambiguous.
        public static ValueExpression ResolveProxy(this ScopedApi<ModelReaderWriterOptions> mrwOptions, ValueExpression model, CSharpType modelType)
            => mrwOptions.Invoke(nameof(ModelReaderWriterOptions.ResolveProxy), [model], [modelType], false);

        // clientOptions.TryCreateModelReaderWriterOptions(format, out ModelReaderWriterOptions name)
        // The client options are the client pipeline's options type, which provides this method when it carries model proxies.
        public static ScopedApi<bool> TryCreateModelReaderWriterOptions(this ParameterProvider clientOptions, ValueExpression format, string name, out VariableExpression options)
            => clientOptions.Invoke(
                nameof(ClientPipelineOptions.TryCreateModelReaderWriterOptions),
                format,
                new DeclarationExpression(typeof(ModelReaderWriterOptions), name, out options, isOut: true)).As<bool>();
#pragma warning restore SCME0007
        public static ScopedApi<string> WireFormat => Literal("W");
        public static ScopedApi<string> JsonFormat => Literal("J");
        public static ScopedApi<string> XmlFormat => Literal("X");
        public static ScopedApi<ModelReaderWriterOptions> JsonFormatProperty => Static(typeof(ModelReaderWriterOptions)).Property(nameof(ModelReaderWriterOptions.Json)).As<ModelReaderWriterOptions>();
        public static ScopedApi<ModelReaderWriterOptions> XmlFormatProperty => Static(typeof(ModelReaderWriterOptions)).Property(nameof(ModelReaderWriterOptions.Xml)).As<ModelReaderWriterOptions>();
        public static ScopedApi<ModelReaderWriterOptions> InitializeWireOptions => New.Instance(typeof(ModelReaderWriterOptions), Wire).As<ModelReaderWriterOptions>();
    }
}
