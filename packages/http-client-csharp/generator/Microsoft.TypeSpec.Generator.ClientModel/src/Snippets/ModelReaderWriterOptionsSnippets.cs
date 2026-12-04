// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ClientModel.Primitives;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Snippets;
using static Microsoft.TypeSpec.Generator.ClientModel.Snippets.ModelSerializationExtensionsSnippets;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Snippets
{
    internal static class ModelReaderWriterOptionsSnippets
    {
        public static ValueExpression Format(this ScopedApi<ModelReaderWriterOptions> mrwOptions) => mrwOptions.Property(nameof(ModelReaderWriterOptions.Format));
#pragma warning disable SCME0007 // Model proxies are evaluation-only.
        public static ValueExpression ProxiesCount(this ScopedApi<ModelReaderWriterOptions> mrwOptions)
            => mrwOptions.Property(nameof(ModelReaderWriterOptions.Proxies)).Property(nameof(ICollection<object>.Count));
#pragma warning restore SCME0007
        public static ValueExpression ResolveProxy(this ScopedApi<ModelReaderWriterOptions> mrwOptions, ValueExpression model)
            => mrwOptions.Invoke(nameof(ModelReaderWriterOptions.ResolveProxy), model);
        internal static ScopedApi<string> WireFormat => Literal("W");
        internal static ScopedApi<string> JsonFormat => Literal("J");
        internal static ScopedApi<string> XmlFormat => Literal("X");
        internal static ScopedApi<ModelReaderWriterOptions> JsonFormatProperty => Static(typeof(ModelReaderWriterOptions)).Property(nameof(ModelReaderWriterOptions.Json)).As<ModelReaderWriterOptions>();
        internal static ScopedApi<ModelReaderWriterOptions> InitializeWireOptions => New.Instance(typeof(ModelReaderWriterOptions), Wire).As<ModelReaderWriterOptions>();
    }
}
