// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Text.Json;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Snippets
{
    internal static class JsonPropertySnippets
    {
        private const string ThrowNonNullablePropertyIsNullMethodName = "ThrowNonNullablePropertyIsNull";
        internal const string TryGetJsonPatchPathMethodName = "TryGetJsonPatchPath";

        public static ScopedApi<string> Name(this ScopedApi<JsonProperty> jsonProperty)
            => jsonProperty.Property(nameof(JsonProperty.Name)).As<string>();

        public static ScopedApi<JsonElement> Value(this ScopedApi<JsonProperty> jsonProperty)
            => jsonProperty.Property(nameof(JsonProperty.Value)).As<JsonElement>();
        public static ScopedApi<JsonElement> ValueKind(this ScopedApi<JsonProperty> jsonProperty)
            => Value(jsonProperty).Property(nameof(JsonProperty.Value.ValueKind)).As<JsonElement>();

        public static ScopedApi<bool> NameEquals(this ScopedApi<JsonProperty> jsonProperty, string value)
            => jsonProperty.Invoke(nameof(JsonProperty.NameEquals), LiteralU8(value)).As<bool>();

        public static MethodBodyStatement ThrowNonNullablePropertyIsNull(this ScopedApi<JsonProperty> property)
            => property.Invoke(ThrowNonNullablePropertyIsNullMethodName).Terminate();

        public static ScopedApi<bool> TryGetJsonPatchPath(this ScopedApi<JsonProperty> property, out ScopedApi<byte[]> jsonPath)
        {
            var jsonPathDeclaration = new VariableExpression(typeof(byte[]), "jsonPath");
            jsonPath = jsonPathDeclaration.As<byte[]>();
            return property.Invoke(TryGetJsonPatchPathMethodName, [new DeclarationExpression(jsonPathDeclaration, true)], null, false).As<bool>();
        }
    }
}
