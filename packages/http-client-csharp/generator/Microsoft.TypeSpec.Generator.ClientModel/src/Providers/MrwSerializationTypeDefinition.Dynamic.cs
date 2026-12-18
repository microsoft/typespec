// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    public partial class MrwSerializationTypeDefinition
    {
#pragma warning disable SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
        private MethodBodyStatement CreateDictionarySerializationWithPatch(
            DictionaryExpression dictionary,
            SerializationFormat serializationFormat,
            ScopedApi<JsonPatch> patchSnippet,
            string serializedName,
            List<ValueExpression>? parentIndices = null,
            ValueExpression? parentHasPatch = null,
            bool suppressPatchLogic = false,
            InputType? inputType = null)
        {
            parentIndices ??= [];

            MethodBodyStatement CreateDictionaryItemSerialization(KeyValuePairExpression item, ValueExpression? itemParentHasPatch, bool itemSuppressPatchLogic)
            {
                List<ValueExpression> itemChildIndices = item.ValueType.IsCollection
                    ? [.. parentIndices, item.Key]
                    : parentIndices;

                return new MethodBodyStatement[]
                {
                    _utf8JsonWriterSnippet.WritePropertyName(item.Key),
                    CreateElementSerializationWithPatch(
                        item.Value,
                        item.ValueType,
                        patchSnippet,
                        serializationFormat,
                        serializedName,
                        itemChildIndices,
                        itemParentHasPatch,
                        itemSuppressPatchLogic,
                        GetCollectionItemInputType(inputType))
                };
            }

            // The collection is known to have no relevant patch at or below this level, so skip building
            // any path-dependent patch checks entirely instead of materializing a dead patched branch.
            if (suppressPatchLogic)
            {
                var noPatchForeachStatement = new ForEachStatement("item", dictionary, out KeyValuePairExpression noPatchKeyValuePair);
                noPatchForeachStatement.Add(CreateDictionaryItemSerialization(noPatchKeyValuePair, null, itemSuppressPatchLogic: true));

                return new MethodBodyStatement[]
                {
                    _utf8JsonWriterSnippet.WriteStartObject(),
                    noPatchForeachStatement,
                    _utf8JsonWriterSnippet.WriteEndObject()
                };
            }

            var jsonPathTemplate = BuildJsonPathForElement(serializedName, parentIndices);
            MethodBodyStatement? hasPatchDeclaration = null;
            ValueExpression hasPatch;
            if (parentHasPatch == null)
            {
                hasPatchDeclaration = Declare(
                    "hasPatch",
                    typeof(bool),
                    patchSnippet.Contains(LiteralU8("$"), LiteralU8(serializedName)),
                    out var localHasPatch);
                hasPatch = localHasPatch;
            }
            else
            {
                hasPatch = parentHasPatch;
            }

            ValueExpression jsonPath = parentIndices.Count > 0
                ? Utf8Snippets.GetBytes(new FormattableStringExpression(jsonPathTemplate, [.. parentIndices]).As<string>())
                : LiteralU8(jsonPathTemplate);

            var foreachStatement = new ForEachStatement("item", dictionary, out KeyValuePairExpression keyValuePair);

            const int BufferSize = 256;
            var bufferDeclaration = Declare(
                "buffer",
                new CSharpType(typeof(Span<byte>)),
                New.Array(typeof(byte), isStackAlloc: true, Int(BufferSize)),
                out var bufferVar);
            var bytesWrittenDeclaration = Declare(
                "bytesWritten",
                typeof(int),
                Utf8Snippets.GetBytes(keyValuePair.Key.Invoke("AsSpan"), bufferVar),
                out var bytesWrittenVar);
            var patchContainsKey = patchSnippet.Contains(jsonPath, Utf8Snippets.GetBytes(keyValuePair.Key.As<string>()));
            var patchContainsNet8Declaration = Declare(
                "patchContains",
                typeof(bool),
                new TernaryConditionalExpression(
                    bytesWrittenVar.Equal(Int(BufferSize)),
                    patchContainsKey,
                    patchSnippet.Contains(
                        jsonPath,
                        ReadOnlySpanSnippets.Slice(bufferVar, Int(0), bytesWrittenVar))),
                out var patchContainsNet8Var);

            // Process key-value pair if patch doesn't contain it
            var ifPatchDoesNotContainStatement = new IfStatement(Not(patchContainsNet8Var))
            {
                CreateDictionaryItemSerialization(keyValuePair, hasPatch, itemSuppressPatchLogic: false)
            };

            var innerIfElseProcessorStatement = new IfElsePreprocessorStatement(
                "NET8_0_OR_GREATER",
                new MethodBodyStatement[] { bytesWrittenDeclaration, patchContainsNet8Declaration },
                new DeclarationExpression(new VariableExpression(patchContainsNet8Var.Type, patchContainsNet8Var.Declaration))
                    .Assign(patchContainsKey)
                    .Terminate());

            foreachStatement.Add(innerIfElseProcessorStatement);
            foreachStatement.Add(ifPatchDoesNotContainStatement);

            var patchedStatements = new MethodBodyStatement[]
            {
                new IfElsePreprocessorStatement("NET8_0_OR_GREATER", bufferDeclaration),
                foreachStatement,
                MethodBodyStatement.EmptyLine,
                patchSnippet.WriteTo(_utf8JsonWriterSnippet, jsonPath).Terminate()
            };

            var unpatchedForeachStatement = new ForEachStatement("item", dictionary, out KeyValuePairExpression unpatchedKeyValuePair);
            // This branch only runs when the collection has no relevant patch, so serializers can skip path-dependent patch work.
            unpatchedForeachStatement.Add(CreateDictionaryItemSerialization(unpatchedKeyValuePair, null, itemSuppressPatchLogic: true));

            var dictionaryStatements = new List<MethodBodyStatement>
            {
                _utf8JsonWriterSnippet.WriteStartObject(),
            };
            if (hasPatchDeclaration != null)
            {
                dictionaryStatements.Add(hasPatchDeclaration);
            }

            dictionaryStatements.Add(new IfElseStatement(hasPatch.As<bool>(), patchedStatements, unpatchedForeachStatement));
            dictionaryStatements.Add(_utf8JsonWriterSnippet.WriteEndObject());
            return dictionaryStatements.ToArray();
        }

        private MethodBodyStatement CreateListSerializationWithPatch(
            ValueExpression collection,
            CSharpType type,
            bool isReadOnlySpan,
            ScopedApi<JsonPatch> patchSnippet,
            SerializationFormat serializationFormat,
            string serializedName,
            List<ValueExpression>? parentIndices = null,
            ValueExpression? parentHasPatch = null,
            bool suppressPatchLogic = false,
            InputType? inputType = null)
        {
            parentIndices ??= [];
            var indexDeclaration = Declare<int>("i", out var indexVar);
            var allIndices = new List<ValueExpression>(parentIndices) { indexVar };

            // Handle model types with their own patch property. This is independent of whether this
            // collection has a relevant patch, so it applies in both the patched and no-patch paths below.
            ScopedApi<bool>? childIsRemovedCondition = null;
            if (ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.TryGetValue(type, out var provider) &&
                provider is ScmModelProvider scmModelProvider && scmModelProvider.JsonPatchProperty != null)
            {
                var childIsRemoved = new IndexerExpression(collection, indexVar)
                    .Property(scmModelProvider.JsonPatchProperty.Name)
                    .As<JsonPatch>()
                    .IsRemoved(LiteralU8("$"));
                if (!type.IsValueType)
                {
                    childIsRemoved = new IndexerExpression(collection, indexVar).NotEqual(Null).And(childIsRemoved);
                }
                childIsRemovedCondition = childIsRemoved;
            }

            string lengthProperty = isReadOnlySpan || type.IsArray
                ? "Length"
                : "Count";

            // The collection is known to have no relevant patch at or below this level, so skip building any
            // path-dependent patch checks entirely instead of materializing a dead patched branch.
            if (suppressPatchLogic)
            {
                var noPatchForStatement = new ForStatement(
                    indexDeclaration.Assign(Literal(0)),
                    indexVar.LessThan(collection.Property(lengthProperty)),
                    indexVar.Increment());
                if (childIsRemovedCondition != null)
                {
                    noPatchForStatement.Add(new IfStatement(childIsRemovedCondition) { Continue });
                }
                noPatchForStatement.Add(CreateElementSerializationWithPatch(
                    new IndexerExpression(collection, indexVar),
                    type,
                    patchSnippet,
                    serializationFormat,
                    serializedName,
                    allIndices,
                    parentHasPatch,
                    suppressPatchLogic: true,
                    inputType: GetCollectionItemInputType(inputType)));

                return new MethodBodyStatement[]
                {
                    _utf8JsonWriterSnippet.WriteStartArray(),
                    noPatchForStatement,
                    _utf8JsonWriterSnippet.WriteEndArray()
                };
            }

            var jsonPathTemplate = BuildJsonPathForElement(serializedName, parentIndices);
            // The prefix overload includes indexed descendants, unlike an exact-path Contains check.
            // Nested collections under the same serialized property can reuse the parent guard.
            MethodBodyStatement? hasPatchDeclaration = null;
            ValueExpression hasPatch;
            if (parentHasPatch == null)
            {
                hasPatchDeclaration = Declare(
                    "hasPatch",
                    typeof(bool),
                    patchSnippet.Contains(LiteralU8("$"), LiteralU8(serializedName)),
                    out var localHasPatch);
                hasPatch = localHasPatch;
            }
            else
            {
                hasPatch = parentHasPatch;
            }

            var patchIsRemovedCondition = hasPatch.As<bool>().And(patchSnippet.IsRemoved(
                Utf8Snippets.GetBytes(
                    new FormattableStringExpression(jsonPathTemplate + $"[{{{parentIndices.Count}}}]", allIndices)
                .As<string>())));

            if (childIsRemovedCondition != null)
            {
                patchIsRemovedCondition = patchIsRemovedCondition.Or(childIsRemovedCondition);
            }

            var forStatement = new ForStatement(
                indexDeclaration.Assign(Literal(0)),
                indexVar.LessThan(collection.Property(lengthProperty)),
                indexVar.Increment())
            {
                new MethodBodyStatement[]
                {
                    new IfStatement(patchIsRemovedCondition) { Continue },
                    CreateElementSerializationWithPatch(
                        new IndexerExpression(collection, indexVar),
                        type,
                        patchSnippet,
                        serializationFormat,
                        serializedName,
                        allIndices,
                        hasPatch,
                        inputType: GetCollectionItemInputType(inputType))
                }
            };

            MethodBodyStatement writeToPatchStatement = parentIndices.Count == 0
                ? patchSnippet.WriteTo(_utf8JsonWriterSnippet, LiteralU8(jsonPathTemplate)).Terminate()
                : patchSnippet.WriteTo(_utf8JsonWriterSnippet, Utf8Snippets.GetBytes(new FormattableStringExpression(jsonPathTemplate, parentIndices).As<string>())).Terminate();
            if (parentIndices.Count > 0)
            {
                writeToPatchStatement = new IfStatement(hasPatch.As<bool>()) { writeToPatchStatement };
            }

            var listStatements = new List<MethodBodyStatement>
            {
                _utf8JsonWriterSnippet.WriteStartArray()
            };
            if (hasPatchDeclaration != null)
            {
                listStatements.Add(hasPatchDeclaration);
            }

            listStatements.Add(forStatement);
            listStatements.Add(writeToPatchStatement);
            listStatements.Add(_utf8JsonWriterSnippet.WriteEndArray());
            return listStatements.ToArray();
        }

        private MethodBodyStatement CreateElementSerializationWithPatch(
            ValueExpression element,
            CSharpType elementType,
            ScopedApi<JsonPatch> patchSnippet,
            SerializationFormat serializationFormat,
            string serializedName,
            List<ValueExpression> currentIndices,
            ValueExpression? parentHasPatch = null,
            bool suppressPatchLogic = false,
            InputType? inputType = null)
        {
            var nestedSerialization = elementType switch
            {
                { IsList: true } or { IsArray: true } => CreateListSerializationWithPatch(
                    element,
                    elementType.Arguments[0],
                    elementType.ElementType.IsFrameworkType && elementType.ElementType.FrameworkType == typeof(ReadOnlySpan<>), // isReadOnlySpan
                    patchSnippet,
                    serializationFormat,
                    serializedName,
                    currentIndices,
                    parentHasPatch,
                    suppressPatchLogic,
                    inputType),
                { IsDictionary: true } => CreateDictionarySerializationWithPatch(
                    new DictionaryExpression(elementType, element),
                    serializationFormat,
                    patchSnippet,
                    serializedName,
                    currentIndices,
                    parentHasPatch,
                    suppressPatchLogic,
                    inputType),
                _ => null
            };

            if (nestedSerialization != null)
            {
                return TypeRequiresNullCheckInSerialization(elementType)
                    ? new[]
                    {
                        new IfStatement(element.Equal(Null)) { _utf8JsonWriterSnippet.WriteNullValue(), Continue },
                        nestedSerialization
                    }
                    : nestedSerialization;
            }

            if (DiscriminatedUnionSerialization.RequiresEnvelope(inputType, elementType))
            {
                return DiscriminatedUnionSerialization.SerializeValue(
                    inputType!, elementType, element, _utf8JsonWriterSnippet, _mrwOptionsParameterSnippet);
            }

            return CreateNullCheckAndSerializationStatement(
                elementType,
                element,
                serializationFormat,
                serializedName);
        }

        private static InputType? GetCollectionItemInputType(InputType? inputType) => inputType switch
        {
            InputNullableType nullable => GetCollectionItemInputType(nullable.Type),
            InputArrayType array => array.ValueType,
            InputDictionaryType dictionary => dictionary.ValueType,
            _ => null
        };

        private MethodBodyStatement CreateEnvelopeSerializationStatement(
            InputType inputType, CSharpType type, ValueExpression value, string serializedName)
        {
            if (_jsonPatchProperty is not null)
            {
                if (type.IsList)
                {
                    return CreateListSerializationWithPatch(value, type.ElementType, false,
                        _jsonPatchProperty.As<JsonPatch>(), SerializationFormat.Default, serializedName, inputType: inputType);
                }
                if (type.IsDictionary)
                {
                    return CreateDictionarySerializationWithPatch(new DictionaryExpression(type, value),
                        SerializationFormat.Default, _jsonPatchProperty.As<JsonPatch>(), serializedName, inputType: inputType);
                }
            }
            return DiscriminatedUnionSerialization.SerializeValue(inputType, type, value, _utf8JsonWriterSnippet, _mrwOptionsParameterSnippet);
        }

        private IfElseStatement CreateConditionalPatchSerializationStatement(
            string serializedName,
            ScopedApi<bool>? condition,
            MethodBodyStatement writePropertySerializationStatement,
            MethodBodyStatement? elseStatementBody)
        {
            string jsonPath = BuildJsonPathForElement(serializedName, []);
            var ifPatchIsNotRemoved = new IfStatement(Not(_jsonPatchProperty!.As<JsonPatch>().IsRemoved(LiteralU8(jsonPath))))
            {
                _utf8JsonWriterSnippet.WritePropertyName(serializedName),
                JsonPatchSnippets.WriteTo(
                    _jsonPatchProperty!.As<JsonPatch>(),
                    _utf8JsonWriterSnippet,
                    LiteralU8(jsonPath)).Terminate()
            };
            var ifPatchContainsJson = new IfStatement(_jsonPatchProperty!.As<JsonPatch>().Contains(LiteralU8(jsonPath)))
            {
                ifPatchIsNotRemoved
            };

            if (condition == null)
            {
                return new IfElseStatement(ifPatchContainsJson, [], elseStatementBody);
            }

            var elseifPropertyIsDefined = new IfStatement(condition)
            {
                writePropertySerializationStatement
            };
            return new IfElseStatement(ifPatchContainsJson, [elseifPropertyIsDefined], elseStatementBody);
        }

        private MethodProvider BuildPropagateGetMethod()
        {
            var jsonPathParameter = new ParameterProvider("jsonPath", $"", typeof(ReadOnlySpan<byte>));
            var valueParameter = new ParameterProvider("value", $"", typeof(JsonPatch.EncodedValue), isOut: true);

            var signature = new MethodSignature(
                "PropagateGet",
                $"",
                MethodSignatureModifiers.Private,
                typeof(bool),
                $"",
                [jsonPathParameter, valueParameter]);

            var bodyStatements = new MethodBodyStatement[]
            {
                Declare("local", typeof(ReadOnlySpan<byte>), jsonPathParameter.Invoke("SliceToStartOfPropertyName"),
                    out var localVariable),
                valueParameter.Assign(Default).Terminate(),
                BuildDynamicPropertyIfStatements(localVariable, valueParameter, propagateGet: true), Return(False)
            };
            return new MethodProvider(
                signature,
                bodyStatements,
                _model,
                suppressions: [ScmModelProvider.JsonPatchSuppression]);
        }

        private MethodProvider BuildPropagateSetMethod()
        {
            var jsonPathParameter = new ParameterProvider("jsonPath", $"", typeof(ReadOnlySpan<byte>));
            var valueParameter = new ParameterProvider("value", $"", typeof(JsonPatch.EncodedValue));

            var signature = new MethodSignature(
                "PropagateSet",
                $"",
                MethodSignatureModifiers.Private,
                typeof(bool),
                $"",
                [jsonPathParameter, valueParameter]);

            var bodyStatements = new MethodBodyStatement[]
            {
                Declare("local", typeof(ReadOnlySpan<byte>), jsonPathParameter.Invoke("SliceToStartOfPropertyName"),
                    out var localVariable),
                BuildDynamicPropertyIfStatements(localVariable, valueParameter, propagateGet: false), Return(False)
            };
            return new MethodProvider(
                signature,
                bodyStatements,
                _model,
                suppressions: [ScmModelProvider.JsonPatchSuppression]);
        }

        private MethodBodyStatement[] BuildDynamicPropertyIfStatements(
            VariableExpression localVariable,
            ParameterProvider valueParameter,
            bool propagateGet)
        {
            // Collect dynamic properties from current model AND all base models
            var allDynamicProperties = new List<PropertyProvider>();
            var allDynamicCollectionProperties = new List<PropertyProvider>();

            // Traverse the inheritance hierarchy to collect all dynamic properties
            var currentModel = _model;
            while (currentModel != null)
            {
                var properties = currentModel.CanonicalView.Properties;

                // Add direct dynamic properties
                var dynamicProperties = properties.Where(p =>
                    p.WireInfo != null &&
                    ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.TryGetValue(p.Type, out var provider) &&
                    provider is ScmModelProvider { JsonPatchProperty: not null });
                allDynamicProperties.AddRange(dynamicProperties);

                // Add dynamic collection properties
                var dynamicCollectionProperties = properties
                    .Where(p => p.Type.IsCollection &&
                        p.WireInfo != null &&
                        ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.TryGetValue(
                            p.Type.GetNestedElementType(),
                            out var provider) &&
                        provider is ScmModelProvider { JsonPatchProperty: not null });
                allDynamicCollectionProperties.AddRange(dynamicCollectionProperties);

                // Move to base model
                currentModel = currentModel.BaseModelProvider as ScmModelProvider;
            }

            var statements = new List<MethodBodyStatement>();

            foreach (var property in allDynamicProperties)
            {
                var patchProperty = ((MemberExpression)property).Property("Patch").As<JsonPatch>();
                var jsonSerializedName = GetJsonSerializedName(property.WireInfo!);
                var ifStatement = new IfStatement(localVariable.Invoke("StartsWith", LiteralU8(jsonSerializedName)));
                if (!property.Type.IsValueType)
                {
                    ifStatement.Add(new IfStatement(((ValueExpression)property).Equal(Null))
                    {
                        Return(False)
                    });
                }
                ifStatement.Add(
                    propagateGet
                        ? Return(patchProperty.TryGetEncodedValue(
                            IndexerExpression.FromCollection(
                                Spread(LiteralU8("$")),
                                Spread(ReadOnlySpanSnippets.Slice(
                                    localVariable,
                                    LiteralU8(jsonSerializedName).Property("Length")))),
                            valueParameter))
                        : new MethodBodyStatement[]
                        {
                            patchProperty.Set(
                                IndexerExpression.FromCollection(
                                    Spread(LiteralU8("$")),
                                    Spread(ReadOnlySpanSnippets.Slice(
                                        localVariable,
                                        LiteralU8(jsonSerializedName).Property("Length")))),
                                valueParameter),
                            Return(True)
                        });
                statements.Add(ExperimentalApiHelpers.Suppress(ifStatement, ExperimentalApiHelpers.GetMemberSuppressions(property)));
            }

            foreach (var property in allDynamicCollectionProperties)
            {
                var indexableProperty = new IndexableExpression(property);
                statements.Add(ExperimentalApiHelpers.Suppress(
                    new IfStatement(
                        localVariable.Invoke("StartsWith", LiteralU8(GetJsonSerializedName(property.WireInfo!))))
                    {
                        BuildCollectionIfStatements(
                            property,
                            propagateGet,
                            valueParameter,
                            localVariable)
                    }, ExperimentalApiHelpers.GetMemberSuppressions(property)));
            }

            if (statements.Count > 0)
            {
                statements.Insert(0, MethodBodyStatement.EmptyLine);
            }

            return [.. statements];
        }

        private MethodBodyStatement[] BuildCollectionIfStatements(
            PropertyProvider property,
            bool propagateGet,
            ParameterProvider valueParameter,
            VariableExpression localVariable)
        {
            var statements = new List<MethodBodyStatement>();
            var currentType = property.Type;
            var accessorChain = new List<ValueExpression> { new IndexableExpression(property) };
            ValueExpression? remainderSlice = null;
            bool isFirstLevel = true;

            statements.Add(Declare("propertyLength", typeof(int),
                LiteralU8(GetJsonSerializedName(property.WireInfo!)).Property("Length"),
                out var propertyLength));

            statements.Add(Declare("currentSlice", typeof(ReadOnlySpan<byte>),
                localVariable.Invoke("Slice", propertyLength), out var currentSlice));

            // Parse each level of nesting while we still have collections
            while (currentType.IsCollection)
            {
                bool hasNestedCollection = currentType.ElementType.IsCollection;
                if (!currentType.IsValueType)
                {
                    statements.Add(new IfStatement(accessorChain.Last().Equal(Null))
                    {
                        Return(False)
                    });
                }

                if (currentType.IsList || currentType.IsArray)
                {
                    // When PropagateGet and the outermost element is a direct dynamic model,
                    // add an IsEmpty check so that array-level paths (e.g. "$.properties.items")
                    // can be resolved via serialization of the CLR collection.
                    if (propagateGet && isFirstLevel && IsDirectDynamicListProperty(property))
                    {
                        string tryResolveMethodName = GetDynamicCollectionHelperName(property, active: false);
                        VariableExpression valueVar = valueParameter;
                        statements.Add(new IfStatement(ReadOnlySpanSnippets.IsEmpty(currentSlice))
                        {
                            Return(new InvokeMethodExpression(null, tryResolveMethodName,
                                [new ArgumentExpression(valueVar, IsOut: true)]))
                        });
                    }

                    var collection = accessorChain.Last();
                    string lengthPropertyName = currentType.IsArray ? "Length" : "Count";
                    statements.Add(new IfStatement(Not(currentSlice.Invoke(
                        "TryGetIndex",
                        [
                            new DeclarationExpression(typeof(int), "index", out var indexVariable, isOut: true),
                            new DeclarationExpression(typeof(int), "bytesConsumed", out var bytesConsumedVariable, isOut: true)
                        ]).As<bool>()).Or(indexVariable.GreaterThanOrEqual(collection.Property(lengthPropertyName))))
                    {
                        Return(False)
                    });

                    accessorChain.Add(new IndexerExpression(accessorChain.Last(), indexVariable));

                    if (hasNestedCollection)
                    {
                        statements.Add(currentSlice.Assign(ReadOnlySpanSnippets.Slice(currentSlice, bytesConsumedVariable)).Terminate());
                    }
                    else
                    {
                        remainderSlice = ReadOnlySpanSnippets.Slice(currentSlice, bytesConsumedVariable);
                    }
                }
                else if (currentType.IsDictionary)
                {
                    statements.Add(Declare("key", typeof(string),
                        JsonPatchSnippets.GetFirstPropertyName(
                            currentSlice,
                            new DeclarationExpression(typeof(int), "i", out var index, isOut: true)),
                        out var keyVariable));

                    statements.Add(new IfStatement(Not(accessorChain.Last().Invoke(
                        "TryGetValue",
                        keyVariable,
                        new DeclarationExpression(currentType.ElementType, "item", out var itemVariable, isOut: true))))
                    {
                        Return(False)
                    });

                    accessorChain.Add(itemVariable);

                    if (hasNestedCollection)
                    {
                        statements.Add(currentSlice.Assign(JsonPatchSnippets.GetRemainder(currentSlice, index)).Terminate());
                    }
                    else
                    {
                        remainderSlice = JsonPatchSnippets.GetRemainder(currentSlice, index);
                    }
                }

                currentType = currentType.ElementType;
                isFirstLevel = false;
            }

            var finalAccessor = accessorChain.Last();
            if (!currentType.IsValueType)
            {
                statements.Add(new IfStatement(finalAccessor.Equal(Null))
                {
                    Return(False)
                });
            }
            var patchProperty = finalAccessor.Property("Patch").As<JsonPatch>();

            statements.Add(propagateGet
                ? Return(patchProperty.TryGetEncodedValue(
                    IndexerExpression.FromCollection(
                        Spread(LiteralU8("$")),
                        Spread(remainderSlice!)),
                    valueParameter))
                : patchProperty.Set(
                    IndexerExpression.FromCollection(
                        Spread(LiteralU8("$")),
                        Spread(remainderSlice!)),
                    valueParameter));

            if (!propagateGet)
            {
                statements.Add(Return(True));
            }

            return [.. statements];
        }

        /// <summary>
        /// Returns true if the property is a list or array whose direct element type is a dynamic model with a Patch property.
        /// Only such properties support the IsEmpty / TryResolveArray pattern.
        /// </summary>
        private static bool IsDirectDynamicListProperty(PropertyProvider property)
        {
            if (!property.Type.IsList && !property.Type.IsArray)
            {
                return false;
            }

            return ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.TryGetValue(
                property.Type.ElementType,
                out var provider) &&
                provider is ScmModelProvider { JsonPatchProperty: not null };
        }

        /// <summary>
        /// Builds the <c>TryResolve{PropertyName}Array</c> helper method that serializes the active
        /// (non-removed) CLR items as a JSON array and returns an <see cref="JsonPatch.EncodedValue"/>.
        /// </summary>
        private MethodProvider BuildTryResolveArrayMethod(PropertyProvider property)
        {
            var valueParameter = new ParameterProvider("value", $"", typeof(JsonPatch.EncodedValue), isOut: true);

            var signature = new MethodSignature(
                GetDynamicCollectionHelperName(property, active: false),
                $"",
                MethodSignatureModifiers.Private,
                typeof(bool),
                $"",
                [valueParameter]);

            var dataDeclStatement = Declare("data", typeof(BinaryData),
                ModelReaderWriterSnippets.Write(
                    new InvokeMethodExpression(null, GetDynamicCollectionHelperName(property, active: true), []),
                    ModelReaderWriterOptionsSnippets.JsonFormatProperty),
                out var dataVar);

            var tempPatchDeclStatement = Declare("tempPatch", typeof(JsonPatch), New.Instance(typeof(JsonPatch)), out var tempPatchVar);

            var bodyStatements = new MethodBodyStatement[]
            {
                valueParameter.Assign(Default).Terminate(),
                dataDeclStatement,
                tempPatchDeclStatement,
                tempPatchVar.As<JsonPatch>().Set(LiteralU8("$"), dataVar.Invoke("ToMemory").Property("Span")),
                Return(tempPatchVar.As<JsonPatch>().TryGetEncodedValue(LiteralU8("$"), valueParameter))
            };

            return new MethodProvider(
                signature,
                bodyStatements,
                _model,
                suppressions: ExperimentalApiHelpers.MergeSuppressions(
                    [ScmModelProvider.JsonPatchSuppression], ExperimentalApiHelpers.GetMemberSuppressions(property)));
        }

        /// <summary>
        /// Builds the <c>Active{PropertyName}</c> iterator that yields non-removed items from the CLR collection.
        /// </summary>
        private MethodProvider BuildActiveItemsMethod(PropertyProvider property)
        {
            var elementType = property.Type.ElementType;
            var returnType = new CSharpType(typeof(IEnumerable<>), elementType);

            var signature = new MethodSignature(
                GetDynamicCollectionHelperName(property, active: true),
                $"",
                MethodSignatureModifiers.Private,
                returnType,
                $"",
                []);

            var propertyExpr = new IndexableExpression(property);
            string lengthPropertyName = property.Type.IsArray ? "Length" : "Count";

            var indexDeclaration = Declare<int>("i", out var indexVar);
            var item = propertyExpr[indexVar];
            var isActive = Not(item.Property("Patch").As<JsonPatch>().IsRemoved(LiteralU8("$")));
            if (!elementType.IsValueType)
            {
                isActive = item.Equal(Null).Or(isActive);
            }
            var serializedName = GetJsonSerializedName(property.WireInfo!);
            var hasPatchDeclaration = Declare(
                "hasPatch",
                typeof(bool),
                _jsonPatchProperty!.As<JsonPatch>().Contains(LiteralU8("$"), LiteralU8(serializedName)),
                out var hasPatch);
            var itemPath = Utf8Snippets.GetBytes(new FormattableStringExpression(
                BuildJsonPathForElement(serializedName, [indexVar]),
                [indexVar]).As<string>());
            isActive = Not(hasPatch).Or(Not(_jsonPatchProperty!.As<JsonPatch>().IsRemoved(itemPath))).And(isActive);
            var forStatement = new ForStatement(
                indexDeclaration.Assign(Literal(0)),
                indexVar.LessThan(((ValueExpression)property).Property(lengthPropertyName)),
                indexVar.Increment())
            {
                new IfStatement(isActive)
                {
                    YieldReturn(item)
                }
            };

            var bodyStatements = new MethodBodyStatement[]
            {
                new IfStatement(Not(OptionalSnippets.IsCollectionDefined(property, property.Type)))
                {
                    YieldBreak()
                },
                hasPatchDeclaration,
                forStatement
            };

            return new MethodProvider(
                signature,
                bodyStatements,
                _model,
                suppressions: ExperimentalApiHelpers.MergeSuppressions(
                    [ScmModelProvider.JsonPatchSuppression], ExperimentalApiHelpers.GetMemberSuppressions(property)));
        }

        private Dictionary<(PropertyProvider Property, bool Active), string>? _dynamicCollectionHelperNames;

        private string GetDynamicCollectionHelperName(PropertyProvider property, bool active)
        {
            if (_dynamicCollectionHelperNames is null)
            {
                var properties = GetQualifyingDynamicListProperties();
                var originalNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (var value in properties)
                {
                    originalNames.Add($"TryResolve{value.Name}Array");
                    originalNames.Add($"Active{value.Name}");
                }
                var reservedNames = _model.CanonicalView.Properties.Select(value => value.Name)
                    .Concat(_model.CanonicalView.Fields.Select(value => value.Name))
                    .Concat(_model.CustomCodeView?.Methods.Where(method => method.Signature.ExplicitInterface is null)
                        .Select(method => method.Signature.Name) ?? [])
                    .Concat(GetReservedMemberNames(_inputModel, _model.Name))
                    .Append(_model.Name).ToHashSet(StringComparer.Ordinal);
                _dynamicCollectionHelperNames = [];
                foreach (var value in properties)
                {
                    Allocate(value, false, $"TryResolve{value.Name}Array");
                    Allocate(value, true, $"Active{value.Name}");
                }

                void Allocate(PropertyProvider value, bool activeHelper, string preferredName)
                {
                    if (!_dynamicCollectionHelperNames.TryAdd((value, activeHelper), preferredName))
                    {
                        return;
                    }
                    var name = preferredName;
                    for (int suffix = 1; reservedNames.Contains(name) || name != preferredName && originalNames.Contains(name); suffix++)
                    {
                        name = $"{preferredName}{suffix}";
                    }
                    reservedNames.Add(name);
                    _dynamicCollectionHelperNames[(value, activeHelper)] = name;
                }
            }
            return _dynamicCollectionHelperNames[(property, active)];
        }

        /// <summary>
        /// Returns all collection properties from this model and its base models that qualify for the
        /// PropagateGet pattern (outermost element is a direct dynamic model with a Patch property).
        /// </summary>
        private List<PropertyProvider> GetQualifyingDynamicListProperties()
        {
            var result = new List<PropertyProvider>();
            var currentModel = _model;
            while (currentModel != null)
            {
                var qualifyingProps = currentModel.CanonicalView.Properties
                    .Where(p => p.WireInfo != null && IsDirectDynamicListProperty(p));
                result.AddRange(qualifyingProps);
                currentModel = currentModel.BaseModelProvider as ScmModelProvider;
            }
            return result;
        }

#pragma warning restore SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

        private static string BuildJsonPathForElement(string propertySerializedName, List<ValueExpression> indices)
        {
            var count = indices.Count;
            var result = $"$.{propertySerializedName}";
            for (int i = 0; i < count; i++)
            {
                result += indices[i] is MemberExpression
                    ? $"[\\\"{{{i}}}\\\"]"
                    : $"[{{{i}}}]";
            }

            return result;
        }

        private static ValueExpression GetDeserializationMethodInvocationForType(
            ModelProvider model,
            ScopedApi element,
            ValueExpression? dataVariable = null,
            ValueExpression? optionsVariable = null)
        {
            optionsVariable ??= ModelSerializationExtensionsSnippets.Wire;
            return model is ScmModelProvider { IsDynamicModel: true }
                ? model.Type.Deserialize(element, dataVariable, optionsVariable)
                : model.Type.Deserialize(element, null, optionsVariable);
        }
    }
}
