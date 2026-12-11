// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Buffers;
using System.Buffers.Text;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml;
using Microsoft.TypeSpec.Generator.ClientModel.Primitives;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

#pragma warning disable SCME0004 // FileBinaryContent is evaluation-only.
namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    public sealed partial class ModelSerializationExtensionsDefinition : InternalHelperProvider
    {
        public const string WireOptionsFieldName = "WireOptions";
        public const string JsonDocumentOptionsFieldName = "JsonDocumentOptions";
        private const string WriteStringValueMethodName = "WriteStringValue";
        private const string WriteBase64StringValueMethodName = "WriteBase64StringValue";
        private const string WriteBase64UrlStringValueMethodName = "WriteBase64UrlStringValue";
        private const string WriteNumberValueMethodName = "WriteNumberValue";
        private const string WriteObjectValueMethodName = "WriteObjectValue";
        private const string WriteFileBinaryContentMethodName = "WriteFileBinaryContent";
        internal const string ToWireOptionsMethodName = "ToWireOptions";
        internal const string ModelProxyDiagnosticId = "SCME0007";

        private class WriteObjectValueTemplate<T>
        {
        }

        private readonly CSharpType _t = typeof(WriteObjectValueTemplate<>).GetGenericArguments()[0];

        private readonly MethodSignatureModifiers _methodModifiers = MethodSignatureModifiers.Public |
                                                                     MethodSignatureModifiers.Static |
                                                                     MethodSignatureModifiers.Extension;

        private readonly ParameterProvider _formatParameter =
            new ParameterProvider("format", FormattableStringHelpers.Empty, typeof(string));

        private readonly ParameterProvider _propertyParameter =
            new ParameterProvider("property", FormattableStringHelpers.Empty, typeof(JsonProperty));

        public ModelSerializationExtensionsDefinition()
        {
            WireOptionsField = new FieldProvider(
                modifiers: FieldModifiers.Internal | FieldModifiers.Static | FieldModifiers.ReadOnly,
                type: typeof(ModelReaderWriterOptions),
                name: WireOptionsFieldName,
                initializationValue: New.Instance(typeof(ModelReaderWriterOptions), Literal("W")),
                enclosingType: this);

            _jsonDocumentOptionsField = new FieldProvider(
                modifiers: FieldModifiers.Internal | FieldModifiers.Static | FieldModifiers.ReadOnly,
                type: typeof(JsonDocumentOptions),
                name: JsonDocumentOptionsFieldName,
                initializationValue: New.Instance(typeof(JsonDocumentOptions),
                    new Dictionary<ValueExpression, ValueExpression> { [Identifier("MaxDepth")] = Int(256) }),
                enclosingType: this);
            _xmlWriterSettingsField = new FieldProvider(
                modifiers: FieldModifiers.Internal | FieldModifiers.Static | FieldModifiers.ReadOnly,
                type: typeof(XmlWriterSettings),
                name: XmlWriterSettingsFieldName,
                initializationValue: New.Instance(typeof(XmlWriterSettings),
                    new Dictionary<ValueExpression, ValueExpression>
                    {
                        [Identifier("Encoding")] = New.Instance<UTF8Encoding>(False)
                    }),
                enclosingType: this);

            _xmlReaderSettingsField = new FieldProvider(
                modifiers: FieldModifiers.Private | FieldModifiers.Static | FieldModifiers.ReadOnly,
                type: typeof(XmlReaderSettings),
                name: XmlReaderSettingsFieldName,
                initializationValue: New.Instance(typeof(XmlReaderSettings),
                    new Dictionary<ValueExpression, ValueExpression>
                    {
                        [Identifier("DtdProcessing")] = new MemberExpression(typeof(DtdProcessing), nameof(DtdProcessing.Prohibit)),
                        [Identifier("XmlResolver")] = Null,
                        [Identifier("MaxCharactersInDocument")] = Literal(30_000_000),
                        [Identifier("IgnoreProcessingInstructions")] = True,
                        [Identifier("IgnoreComments")] = True
                    }),
                enclosingType: this);
        }

        internal FieldProvider WireOptionsField { get; }
        private readonly FieldProvider _jsonDocumentOptionsField;

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", "Internal", $"{Name}.cs");

        protected override string BuildName() => "ModelSerializationExtensions";

        protected override IReadOnlyList<CSharpType> BuildBodyDependencyTypes() =>
            [ScmCodeModelGenerator.Instance.TypeFormattersDefinition.Type];

        protected override FieldProvider[] BuildFields()
        {
            return [WireOptionsField, _jsonDocumentOptionsField, .. BuildXmlFields()];
        }

        protected override MethodProvider[] BuildMethods()
        {
            var writer = ScmKnownParameters.Utf8JsonWriter.As<Utf8JsonWriter>();
            var dateTimeOffsetValueParameter =
                new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(DateTimeOffset));
            var writeStringDateTimeOffset = new MethodProvider(
                new MethodSignature(
                    Name: WriteStringValueMethodName,
                    Modifiers: _methodModifiers,
                    ReturnType: null,
                    Parameters: [ScmKnownParameters.Utf8JsonWriter, dateTimeOffsetValueParameter, _formatParameter],
                    Description: null, ReturnDescription: null),
                writer.WriteStringValue(TypeFormattersSnippets.ToString(dateTimeOffsetValueParameter,
                    _formatParameter)),
                this,
                XmlDocProvider.Empty);

            var dateTimeValueParameter =
                new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(DateTime));
            var writeStringDateTime = new MethodProvider(
                new MethodSignature(
                    Name: WriteStringValueMethodName,
                    Modifiers: _methodModifiers,
                    ReturnType: null,
                    Parameters: [ScmKnownParameters.Utf8JsonWriter, dateTimeValueParameter, _formatParameter],
                    Description: null, ReturnDescription: null),
                writer.WriteStringValue(TypeFormattersSnippets.ToString(dateTimeValueParameter, _formatParameter)),
                this,
                XmlDocProvider.Empty);

            var timeSpanValueParameter =
                new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(TimeSpan));
            var writeStringTimeSpan = new MethodProvider(
                new MethodSignature(
                    Name: WriteStringValueMethodName,
                    Modifiers: _methodModifiers,
                    ReturnType: null,
                    Parameters: [ScmKnownParameters.Utf8JsonWriter, timeSpanValueParameter, _formatParameter],
                    Description: null, ReturnDescription: null),
                writer.WriteStringValue(TypeFormattersSnippets.ToString(timeSpanValueParameter, _formatParameter)),
                this,
                XmlDocProvider.Empty);

            var charValueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(char));
            var value = charValueParameter.As<char>();
            var writeStringChar = new MethodProvider(
                new MethodSignature(
                    Name: WriteStringValueMethodName,
                    Modifiers: _methodModifiers,
                    ReturnType: null,
                    Parameters: [ScmKnownParameters.Utf8JsonWriter, charValueParameter],
                    Description: null, ReturnDescription: null),
                writer.WriteStringValue(value.InvokeToString(new MemberExpression(typeof(CultureInfo),
                    nameof(CultureInfo.InvariantCulture)))),
                this,
                XmlDocProvider.Empty);

            List<MethodProvider> methods =
            [
                BuildGetObjectMethodProvider(),
                BuildGetBytesFromBase64(),
                BuildGetDateTimeOffsetMethodProvider(),
                BuildGetTimeSpanMethodProvider(),
                BuildGetCharMethodProvider(),
                BuildThrowNonNullablePropertyIsNullMethodProvider(),
                BuildGetRequiredStringMethodProvider(),
                writeStringDateTimeOffset,
                writeStringDateTime,
                writeStringTimeSpan,
                writeStringChar,
                BuildWriteBase64StringValueMethodProvider(),
                BuildWriteBase64StringValueBinaryDataMethodProvider(),
                BuildWriteBase64UrlStringValueMethodProvider(),
                BuildWriteNumberValueMethodProvider(),
                BuildWriteObjectValueMethodGeneric(),
                BuildWriteObjectValueMethodProvider(),
                BuildGetUtf8BytesMethodProvider(),
                .. BuildModelProxyMethods(),
                .. BuildDynamicModelHelpers(),
                .. BuildXmlExtensionMethods(),
            ];

            if (HasFileBinaryContentJsonModel)
            {
                methods.Add(BuildWriteFileBinaryContentMethodProvider());
            }

            if (HasFileBinaryContentXmlModel)
            {
                methods.Add(BuildWriteFileBinaryContentXmlMethodProvider());
            }

            return [.. methods];
        }

        protected override SuppressionStatement[] BuildDisabledFileWarnings()
            => HasFileBinaryContentJsonModel || HasFileBinaryContentXmlModel
                ? [new SuppressionStatement(null, Literal(ScmModelProvider.FileBinaryContentDiagnosticId), ScmModelProvider.ScmEvaluationTypeSuppressionJustification)]
                : [];

        private bool HasFileBinaryContentJsonModel
            => _hasFileBinaryContentJsonModel ??= HasFileTypeForUsage(InputModelTypeUsage.Json);
        private bool? _hasFileBinaryContentJsonModel;

        private bool HasFileBinaryContentXmlModel
            => _hasFileBinaryContentXmlModel ??= HasFileTypeForUsage(InputModelTypeUsage.Xml);
        private bool? _hasFileBinaryContentXmlModel;

        private static bool HasFileTypeForUsage(InputModelTypeUsage usage)
        {
            foreach (var model in ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Models)
            {
                if (!model.Usage.HasFlag(usage))
                {
                    continue;
                }

                foreach (var property in model.Properties)
                {
                    if (IsFileInputType(property.Type))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsFileInputType(InputType type) => type switch
        {
            InputModelType { IsFileType: true } => true,
            InputPrimitiveType { IsFileType: true } => true,
            InputArrayType array => IsFileInputType(array.ValueType),
            InputDictionaryType dictionary => IsFileInputType(dictionary.ValueType),
            InputNullableType nullable => IsFileInputType(nullable.Type),
            _ => false,
        };

        private MethodProvider BuildWriteFileBinaryContentMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(FileBinaryContent));
            var signature = new MethodSignature(
                Name: WriteFileBinaryContentMethodName,
                Description: null,
                Modifiers: _methodModifiers,
                ReturnType: null,
                ReturnDescription: null,
                Parameters: [ScmKnownParameters.Utf8JsonWriter, valueParameter]);

            var writer = ScmKnownParameters.Utf8JsonWriter.As<Utf8JsonWriter>();
            var value = valueParameter.As<FileBinaryContent>();

            // value.TryComputeLength(out long length)
            var tryComputeLength = value.TryComputeLength(out var lengthVariable);
            var length = lengthVariable.As<long>();

            // length <= int.MaxValue
            var fitsInInt = new BinaryOperatorExpression("<=", length, IntSnippets.MaxValue).As<bool>();

            // value.TryComputeLength(out long length) && length <= int.MaxValue ? (int)length : 0
            var capacityExpression = new TernaryConditionalExpression(
                tryComputeLength.And(fitsInInt),
                length.CastTo(typeof(int)),
                Literal(0));

            var declareCapacity = Declare("capacity", typeof(int), capacityExpression, out var capacity);

            // using MemoryStream stream = new MemoryStream(capacity);
            var declareStream = UsingDeclare(
                "stream",
                typeof(MemoryStream),
                New.Instance<MemoryStream>(capacity),
                out var stream);
            var streamScoped = stream.As<Stream>();

            // value.WriteTo(stream);
            var writeTo = value.WriteTo(streamScoped).Terminate();

            // writer.WriteBase64StringValue(stream.GetBuffer().AsSpan(0, (int)stream.Position));
            var positionAsInt = streamScoped.Position().CastTo(typeof(int));
            var bufferSpan = streamScoped.GetBuffer().Invoke(nameof(MemoryExtensions.AsSpan), [Literal(0), positionAsInt]);
            var writeBase64 = writer.WriteBase64StringValue(bufferSpan);

            var body = new MethodBodyStatement[]
            {
                declareCapacity,
                declareStream,
                writeTo,
                writeBase64,
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        #region JsonElementExtensions MethodProvider builders

        private const string _getBytesFromBase64MethodName = "GetBytesFromBase64";
        private const string _getCharMethodName = "GetChar";
        private const string _getDateTimeOffsetMethodName = "GetDateTimeOffset";
        private const string _getObjectMethodName = "GetObject";
        private const string _getTimeSpanMethodName = "GetTimeSpan";
        private const string _throwNonNullablePropertyIsNullMethodName = "ThrowNonNullablePropertyIsNull";
        private const string _getRequiredStringMethodName = "GetRequiredString";

        private MethodProvider BuildGetObjectMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getObjectMethodName,
                Description: null,
                Modifiers: _methodModifiers,
                ReturnType: typeof(object),
                ReturnDescription: null,
                Parameters: [ScmKnownParameters.JsonElement]);
            var element = ScmKnownParameters.JsonElement.As<JsonElement>();
            var body = new SwitchStatement(element.ValueKind())
            {
                new(JsonValueKindSnippets.String, Return(element.GetString())),
                new(JsonValueKindSnippets.Number,
                    new MethodBodyStatement[]
                    {
                        new IfStatement(element.TryGetInt32(out var intValue)) { Return(intValue) },
                        new IfStatement(element.TryGetInt64(out var longValue)) { Return(longValue) },
                        Return(element.GetDouble())
                    }),
                new(JsonValueKindSnippets.True, Return(True)),
                new(JsonValueKindSnippets.False, Return(False)),
                new([JsonValueKindSnippets.Undefined, JsonValueKindSnippets.Null], Return(Null)),
                new(JsonValueKindSnippets.Object,
                    new MethodBodyStatement[]
                    {
                        Declare("dictionary", New.Dictionary(typeof(string), typeof(object)),
                            out var dictionary),
                        new ForEachStatement("jsonProperty", element.EnumerateObject(), out var jsonProperty)
                        {
                            dictionary.Add(jsonProperty.Property(nameof(JsonProperty.Name)),
                                jsonProperty.Property(nameof(JsonProperty.Value)).Invoke("GetObject"))
                        },
                        Return(dictionary)
                    }),
                new(JsonValueKindSnippets.Array,
                    new MethodBodyStatement[]
                    {
                        Declare("list", New.List<object>(), out var list),
                        new ForEachStatement("item", element.EnumerateArray(), out var item)
                        {
                            list.Add(item.Invoke("GetObject"))
                        },
                        Return(list.ToArray())
                    }),
                SwitchCaseStatement.Default(Throw(New.NotSupportedException(
                    new FormattableStringExpression("Not supported value kind {0}", [element.ValueKind()]))))
            };
            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetBytesFromBase64()
        {
            var signature = new MethodSignature(
                Name: _getBytesFromBase64MethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.JsonElement, _formatParameter],
                ReturnType: typeof(byte[]),
                Description: null, ReturnDescription: null);
            var element = ScmKnownParameters.JsonElement.As<JsonElement>();
            var body = new MethodBodyStatement[]
            {
                new IfStatement(element.ValueKindEqualsNull()) { Return(Null) }, MethodBodyStatement.EmptyLine, Return(
                    new SwitchExpression(_formatParameter,
                        new SwitchCaseExpression(Literal("U"),
                            TypeFormattersSnippets.FromBase64UrlString(element.GetRequiredString())),
                        new SwitchCaseExpression(Literal("D"), element.GetBytesFromBase64()),
                        SwitchCaseExpression.Default(ThrowExpression(New.ArgumentException(_formatParameter,
                            new FormattableStringExpression("Format is not supported: '{0}'", [_formatParameter]))))
                    ))
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetDateTimeOffsetMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getDateTimeOffsetMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.JsonElement, _formatParameter],
                ReturnType: typeof(DateTimeOffset),
                Description: null, ReturnDescription: null);
            var element = ScmKnownParameters.JsonElement.As<JsonElement>();
            var body = new SwitchExpression(_formatParameter,
                SwitchCaseExpression.When(Literal("U"), element.ValueKind().Equal(JsonValueKindSnippets.Number),
                    DateTimeOffsetSnippets.FromUnixTimeSeconds(element.GetInt64())),
                // relying on the param check of the inner call to throw ArgumentNullException if GetString() returns null
                SwitchCaseExpression.Default(
                    TypeFormattersSnippets.ParseDateTimeOffset(element.GetString(), _formatParameter))
            );

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetTimeSpanMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getTimeSpanMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.JsonElement, _formatParameter],
                ReturnType: typeof(TimeSpan),
                Description: null, ReturnDescription: null);
            var element = ScmKnownParameters.JsonElement.As<JsonElement>();
            // relying on the param check of the inner call to throw ArgumentNullException if GetString() returns null
            var body = TypeFormattersSnippets.ParseTimeSpan(element.GetString(), _formatParameter);

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetCharMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getCharMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.JsonElement],
                ReturnType: typeof(char),
                Description: null, ReturnDescription: null);
            var element = ScmKnownParameters.JsonElement.As<JsonElement>();
            var body = new IfElseStatement(
                element.ValueKindEqualsString(),
                new MethodBodyStatement[]
                {
                    Declare("text", element.GetString(), out ScopedApi<string> text),
                    new IfStatement(text.Equal(Null).Or(text.Length().NotEqual(Literal(1))))
                    {
                        Throw(New.NotSupportedException(
                            new FormattableStringExpression("Cannot convert \\\"{0}\\\" to a char", [text])))
                    },
                    Return(text.Index(Int(0)))
                },
                Throw(New.NotSupportedException(new FormattableStringExpression("Cannot convert {0} to a char",
                    [element.ValueKind()])))
            );

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildThrowNonNullablePropertyIsNullMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _throwNonNullablePropertyIsNullMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_propertyParameter],
                ReturnType: null,
                Attributes:
                [
                    new AttributeStatement(typeof(ConditionalAttribute), Literal("DEBUG"))
                ],
                Description: null, ReturnDescription: null);
            var property = _propertyParameter.As<JsonProperty>();
            var body = Throw(New.JsonException(new FormattableStringExpression(
                "A property '{0}' defined as non-nullable but received as null from the service. This exception only happens in DEBUG builds of the library and would be ignored in the release build",
                [property.Name()])));

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetRequiredStringMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getRequiredStringMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.JsonElement],
                ReturnType: typeof(string),
                Description: null, ReturnDescription: null);
            var element = ScmKnownParameters.JsonElement.As<JsonElement>();
            var body = new MethodBodyStatement[]
            {
                Declare("value", element.GetString(), out ScopedApi<string> value),
                new IfStatement(value.Equal(Null))
                {
                    Throw(New.InvalidOperationException(new FormattableStringExpression(
                        "The requested operation requires an element of type 'String', but the target element has type '{0}'.",
                        [element.ValueKind()])))
                },
                Return(value)
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        #endregion

        #region Utf8JsonWriterExtensions MethodProvider builders

        private MethodProvider BuildWriteBase64StringValueMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(byte[]));
            var signature = new MethodSignature(
                Name: WriteBase64StringValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.Utf8JsonWriter, valueParameter, _formatParameter],
                ReturnType: null,
                Description: null, ReturnDescription: null);
            var writer = ScmKnownParameters.Utf8JsonWriter.As<Utf8JsonWriter>();
            var value = (ValueExpression)valueParameter;
            var body = new MethodBodyStatement[]
            {
                new IfStatement(value.Equal(Null)) { writer.WriteNullValue(), Return() },
                new SwitchStatement(_formatParameter)
                {
                    new(Literal("U"),
                        new MethodBodyStatement[]
                        {
                            writer.WriteStringValue(
                                TypeFormattersSnippets.ToBase64UrlString(value.As<byte[]>())),
                            Break
                        }),
                    new(Literal("D"),
                        new MethodBodyStatement[] { writer.WriteBase64StringValue(value), Break }),
                    SwitchCaseStatement.Default(Throw(New.ArgumentException(_formatParameter,
                        new FormattableStringExpression("Format is not supported: '{0}'", [_formatParameter]))))
                }
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildWriteBase64StringValueBinaryDataMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(BinaryData));
            var signature = new MethodSignature(
                Name: WriteBase64StringValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.Utf8JsonWriter, valueParameter, _formatParameter],
                ReturnType: null,
                Description: null, ReturnDescription: null);
            var writer = ScmKnownParameters.Utf8JsonWriter.As<Utf8JsonWriter>();
            var value = valueParameter.As<BinaryData>();
            var body = new MethodBodyStatement[]
            {
                new IfStatement(value.Equal(Null)) { writer.WriteNullValue(), Return() },
                new SwitchStatement(_formatParameter)
                {
                    new(Literal("U"),
                        new MethodBodyStatement[]
                        {
                            writer.WriteBase64UrlStringValue(value.ToMemory().Span()),
                            Break
                        }),
                    new(Literal("D"),
                        new MethodBodyStatement[]
                        {
                            writer.WriteBase64StringValue(value.ToMemory().Span()),
                            Break
                        }),
                    SwitchCaseStatement.Default(Throw(New.ArgumentException(_formatParameter,
                        new FormattableStringExpression("Format is not supported: '{0}'", [_formatParameter]))))
                }
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildWriteBase64UrlStringValueMethodProvider()
        {
            var sourceParameter = new ParameterProvider("source", FormattableStringHelpers.Empty, typeof(ReadOnlySpan<byte>));
            var signature = new MethodSignature(
                Name: WriteBase64UrlStringValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.Utf8JsonWriter, sourceParameter],
                ReturnType: null,
                Description: null, ReturnDescription: null);
            var writer = ScmKnownParameters.Utf8JsonWriter.As<Utf8JsonWriter>();
            var encodedVariable = new VariableExpression(typeof(byte[]), "encoded");
            var encoded = new IndexableExpression(encodedVariable);
            var indexVariable = new VariableExpression(typeof(int), "index");
            var index = indexVariable.As<int>();
            var body = new MethodBodyStatement[]
            {
                Declare(encodedVariable, New.Array(typeof(byte),
                    Static(typeof(Base64)).Invoke(nameof(Base64.GetMaxEncodedToUtf8Length), ReadOnlySpanSnippets.Length(sourceParameter)))),
                Declare("status", typeof(OperationStatus),
                    Static(typeof(Base64)).Invoke(nameof(Base64.EncodeToUtf8),
                        [
                            sourceParameter,
                            encodedVariable,
                            new DeclarationExpression(typeof(int), "bytesConsumed", out var bytesConsumed, isOut: true),
                            new DeclarationExpression(typeof(int), "bytesWritten", out var bytesWritten, isOut: true)
                        ]),
                    out var status),
                new IfStatement(status.NotEqual(Static(typeof(OperationStatus)).Property(nameof(OperationStatus.Done)))
                    .Or(bytesConsumed.NotEqual(ReadOnlySpanSnippets.Length(sourceParameter))))
                {
                    Throw(New.InvalidOperationException(Literal("Base64Url encoding did not complete.")))
                },
                new ForStatement(new DeclarationExpression(indexVariable).Assign(Int(0)), index.LessThan(bytesWritten), index.Increment())
                {
                    new IfElseStatement(new IfStatement(encoded[index].Equal(Literal('+').CastTo(typeof(byte))))
                    {
                        encoded[index].Assign(Literal('-').CastTo(typeof(byte))).Terminate()
                    }, new IfElseStatement(new IfStatement(encoded[index].Equal(Literal('/').CastTo(typeof(byte))))
                    {
                        encoded[index].Assign(Literal('_').CastTo(typeof(byte))).Terminate()
                    }, new IfStatement(encoded[index].Equal(Literal('=').CastTo(typeof(byte))))
                    {
                        bytesWritten.Assign(index).Terminate(),
                        Break
                    }))
                },
                writer.WriteStringValue(encodedVariable.Invoke(nameof(MemoryExtensions.AsSpan), [Int(0), bytesWritten]))
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildWriteNumberValueMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(DateTimeOffset));
            var signature = new MethodSignature(
                Name: WriteNumberValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [ScmKnownParameters.Utf8JsonWriter, valueParameter, _formatParameter],
                ReturnType: null,
                Description: null, ReturnDescription: null);
            var writer = ScmKnownParameters.Utf8JsonWriter.As<Utf8JsonWriter>();
            var value = valueParameter.As<DateTimeOffset>();
            var body = new MethodBodyStatement[]
            {
                new IfStatement(_formatParameter.NotEqual(Literal("U")))
                {
                    Throw(New.ArgumentOutOfRangeException(_formatParameter,
                        "Only 'U' format is supported when writing a DateTimeOffset as a Number.")),
                },
                writer.WriteNumberValue(value.ToUnixTimeSeconds())
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildWriteObjectValueMethodProvider()
        {
            ValueExpression value;
            ScopedApi<Utf8JsonWriter> writer;
            ValueExpression options;
            MethodSignature signature = GetWriteObjectValueMethodSignature(null, out value, out writer, out options);
            return new MethodProvider(signature,
                new MethodBodyStatement[] { writer.WriteObjectValue(value.As<object>(), options) },
                this,
                XmlDocProvider.Empty);
        }

        private MethodProvider BuildWriteObjectValueMethodGeneric()
        {
            ValueExpression value;
            ScopedApi<Utf8JsonWriter> writer;
            ValueExpression options;
            MethodSignature signature = GetWriteObjectValueMethodSignature(_t, out value, out writer, out options);
            List<SwitchCaseStatement> cases = new List<SwitchCaseStatement>
            {
                new(Null, new MethodBodyStatement[] { writer.WriteNullValue(), Break })
            };
            cases.Add(
                BuildWriteObjectValueSwitchCase(new CSharpType(typeof(IJsonModel<>), _t), "jsonModel",
                    jsonModel =>
                    {
                        if (!ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsSupportsModelProxies)
                        {
                            return new MethodBodyStatement[]
                            {
                                jsonModel.Invoke(nameof(IJsonModel<object>.Write), writer,
                                    options.NullCoalesce(ModelSerializationExtensionsSnippets.Wire)).Terminate(),
                                Break
                            };
                        }

                        var mrwOptions = options.As<ModelReaderWriterOptions>();
                        return new MethodBodyStatement[]
                        {
                            options.Assign(ModelSerializationExtensionsSnippets.Wire, nullCoalesce: true).Terminate(),
                            // ResolveProxy returns the model itself when no registered proxy handles it.
                            SuppressModelProxyDiagnostic(jsonModel.Assign(mrwOptions.ResolveProxy(jsonModel)).Terminate()),
                            jsonModel.Invoke(nameof(IJsonModel<object>.Write), writer, options).Terminate(),
                            Break
                        };
                    }));
            cases.AddRange(new[]
            {
                // byte[] case
                BuildWriteObjectValueSwitchCase(typeof(byte[]), "bytes",
                    bytes => new MethodBodyStatement[] { writer.WriteBase64StringValue(bytes), Break }),
                // BinaryData case
                BuildWriteObjectValueSwitchCase(typeof(BinaryData), "bytes",
                    bytes => new MethodBodyStatement[] { writer.WriteBase64StringValue(bytes), Break }),
                // JsonElement case
                BuildWriteObjectValueSwitchCase(typeof(JsonElement), "json",
                    json => new MethodBodyStatement[] { json.As<JsonElement>().WriteTo(writer), Break }),
                // int case
                BuildWriteObjectValueSwitchCase(typeof(int), "i",
                    i => new MethodBodyStatement[] { writer.WriteNumberValue(i), Break }),
                // short case
                BuildWriteObjectValueSwitchCase(typeof(short), "shortValue",
                    shortValue => new MethodBodyStatement[] { writer.WriteNumberValue(shortValue), Break }),
                // ushort case
                BuildWriteObjectValueSwitchCase(typeof(ushort), "ushortValue",
                    ushortValue => new MethodBodyStatement[] { writer.WriteNumberValue(ushortValue), Break }),
                // uint case
                BuildWriteObjectValueSwitchCase(typeof(uint), "uintValue",
                    uintValue => new MethodBodyStatement[] { writer.WriteNumberValue(uintValue), Break }),
                // ulong case
                BuildWriteObjectValueSwitchCase(typeof(ulong), "ulongValue",
                    ulongValue => new MethodBodyStatement[] { writer.WriteNumberValue(ulongValue), Break }),
                // decimal case
                BuildWriteObjectValueSwitchCase(typeof(decimal), "d",
                    dec => new MethodBodyStatement[] { writer.WriteNumberValue(dec), Break }),
                // double case
                BuildWriteObjectValueSwitchCase(typeof(double), "d", d => new MethodBodyStatement[]
                {
                    new IfElseStatement(
                        DoubleSnippets.IsNan(d),
                        writer.WriteStringValue(Literal("NaN")),
                        writer.WriteNumberValue(d)),
                    Break
                }),
                // float case
                BuildWriteObjectValueSwitchCase(typeof(float), "f",
                    f => new MethodBodyStatement[] { writer.WriteNumberValue(f), Break }),
                // long case
                BuildWriteObjectValueSwitchCase(typeof(long), "l",
                    l => new MethodBodyStatement[] { writer.WriteNumberValue(l), Break }),
                // string case
                BuildWriteObjectValueSwitchCase(typeof(string), "s",
                    s => new MethodBodyStatement[] { writer.WriteStringValue(s), Break }),
                // bool case
                BuildWriteObjectValueSwitchCase(typeof(bool), "b",
                    b => new MethodBodyStatement[] { writer.WriteBooleanValue(b), Break }),
                // Guid case
                BuildWriteObjectValueSwitchCase(typeof(Guid), "g",
                    g => new MethodBodyStatement[] { writer.WriteStringValue(g), Break }),
                // DateTimeOffset case
                BuildWriteObjectValueSwitchCase(typeof(DateTimeOffset), "dateTimeOffset",
                    dateTimeOffset =>
                        new MethodBodyStatement[] { writer.WriteStringValue(dateTimeOffset, "O"), Break }),
                // DateTime case
                BuildWriteObjectValueSwitchCase(typeof(DateTime), "dateTime",
                    dateTime => new MethodBodyStatement[] { writer.WriteStringValue(dateTime, "O"), Break }),
                // IEnumerable<KeyValuePair<>> case
                BuildWriteObjectValueSwitchCase(typeof(IEnumerable<KeyValuePair<string, object>>), "enumerable",
                    enumerable => new MethodBodyStatement[]
                    {
                        writer.WriteStartObject(),
                        new ForEachStatement("pair", enumerable.As<IEnumerable<KeyValuePair<string, object>>>(),
                            out var pair)
                        {
                            writer.WritePropertyName(pair.Property(nameof(KeyValuePair<string, object>.Key))),
                            writer.WriteObjectValue(
                                pair.Property(nameof(KeyValuePair<string, object>.Value)).As<object>(), options)
                        },
                        writer.WriteEndObject(), Break
                    }),
                // IEnumerable case
                BuildWriteObjectValueSwitchCase(typeof(IEnumerable), "objectEnumerable",
                    objectEnumerable => new MethodBodyStatement[]
                    {
                        writer.WriteStartArray(),
                        new ForEachStatement("item", objectEnumerable.As<IEnumerable>(), out var item)
                        {
                            writer.WriteObjectValue(item.As<object>(), options)
                        },
                        writer.WriteEndArray(), Break
                    }),
                // TimeSpan case
                BuildWriteObjectValueSwitchCase(typeof(TimeSpan), "timeSpan",
                    timeSpan => new MethodBodyStatement[] { writer.WriteStringValue(timeSpan, "P"), Break }),
            });

            if (HasFileBinaryContentJsonModel)
            {
                cases.Add(BuildWriteObjectValueSwitchCase(typeof(FileBinaryContent), "fileBinaryContent",
                    fileBinaryContent => new MethodBodyStatement[]
                    {
                        writer.Invoke(WriteFileBinaryContentMethodName, fileBinaryContent).Terminate(),
                        Break
                    }));
            }

            // default
            cases.Add(SwitchCaseStatement.Default(Throw(New.NotSupportedException(
                new FormattableStringExpression("Not supported type {0}", [value.InvokeGetType()])))));

            return new MethodProvider(signature, new SwitchStatement(value, cases), this, XmlDocProvider.Empty);

            static SwitchCaseStatement BuildWriteObjectValueSwitchCase(CSharpType type,
                string varName,
                Func<VariableExpression, MethodBodyStatement> bodyFunc)
            {
                var declaration = new DeclarationExpression(type, varName, out var variable);
                var body = bodyFunc(variable);

                return new(declaration, body);
            }
        }

        private MethodSignature GetWriteObjectValueMethodSignature(CSharpType? genericArgument,
            out ValueExpression value,
            out ScopedApi<Utf8JsonWriter> writer,
            out ValueExpression options)
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty,
                genericArgument ?? typeof(object));
            var optionsParameter = new ParameterProvider("options", FormattableStringHelpers.Empty,
                typeof(ModelReaderWriterOptions),
                DefaultOf(new CSharpType(typeof(ModelReaderWriterOptions)).WithNullable(true)));
            var parameters = new[] { ScmKnownParameters.Utf8JsonWriter, valueParameter, optionsParameter };
            var signature = new MethodSignature(
                Name: WriteObjectValueMethodName,
                Description: null,
                Modifiers: _methodModifiers,
                ReturnType: null,
                ReturnDescription: null,
                Parameters: parameters,
                GenericArguments: genericArgument != null ? new[] { genericArgument } : null);
            value = (ValueExpression)valueParameter;
            writer = ScmKnownParameters.Utf8JsonWriter.As<Utf8JsonWriter>();
            options = optionsParameter;
            return signature;
        }

        #endregion

        private MethodProvider[] BuildDynamicModelHelpers()
        {
            if (!ScmCodeModelGenerator.Instance.TypeFactory.HasDynamicModels)
            {
                return [];
            }

            return
            [
                BuildSliceToStartOfPropertyNameMethodProvider(),
                BuildGetFirstPropertyNameMethodProvider(),
                BuildTryGetIndexMethodProvider(),
                BuildGetRemainderMethodProvider(),
                BuildGetJsonPatchPathMethodProvider()
            ];
        }

        // Builds a JsonPatch path for a JSON property name so that the name is treated literally rather than as path syntax.
        // The quoted-bracket form ($['name']) preserves names containing '.', but JsonPatch cannot address names that are empty,
        // contain '[' or ']', or start with '$' without containing '.', so those names keep the previous $.name path handling.
        private MethodProvider BuildGetJsonPatchPathMethodProvider()
        {
            var signature = new MethodSignature(
                Name: JsonPropertySnippets.GetJsonPatchPathMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_propertyParameter],
                ReturnType: typeof(byte[]),
                Description: null,
                ReturnDescription: null);

            var declareName = Declare("name", _propertyParameter.As<JsonProperty>().Name(), out var nameVariable);
            var name = nameVariable.As<string>();
            var fallbackPath = IndexerExpression.FromCollection(
                Spread(LiteralU8("$.")),
                Spread(Utf8Snippets.GetBytes(name)));
            var body = new MethodBodyStatement[]
            {
                declareName,
                new IfStatement(name.Length().Equal(Int(0))
                    .Or(name.IndexOf(Literal('[')).GreaterThanOrEqual(Int(0)))
                    .Or(name.IndexOf(Literal(']')).GreaterThanOrEqual(Int(0))))
                {
                    Return(fallbackPath)
                },
                new IfStatement(name.Index(Int(0)).Equal(Literal('$'))
                    .And(name.IndexOf(Literal('.')).LessThan(Int(0))))
                {
                    Return(fallbackPath)
                },
                MethodBodyStatement.EmptyLine,
                Return(IndexerExpression.FromCollection(
                    Spread(LiteralU8("$['")),
                    Spread(Utf8Snippets.GetBytes(name)),
                    Spread(LiteralU8("']"))))
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildSliceToStartOfPropertyNameMethodProvider()
        {
            var jsonPathParameter =
                new ParameterProvider("jsonPath", FormattableStringHelpers.Empty, typeof(ReadOnlySpan<byte>));
            var signature = new MethodSignature(
                Name: "SliceToStartOfPropertyName",
                Modifiers: _methodModifiers,
                Parameters: [jsonPathParameter],
                ReturnType: typeof(ReadOnlySpan<byte>),
                Description: null,
                ReturnDescription: null);

            var declareLocal = Declare("local", typeof(ReadOnlySpan<byte>), jsonPathParameter.AsVariable(),
                out var local);
            var indexable = new IndexableExpression(local);
            var body = new MethodBodyStatement[]
            {
                declareLocal,
                new IfStatement(ReadOnlySpanSnippets.Length(local).LessThan(Int(3)))
                {
                    Return(ReadOnlySpanSnippets.Empty())
                },
                new IfStatement(indexable[Int(0)].NotEqual(Literal('$'))) { Return(ReadOnlySpanSnippets.Empty()) },
                new IfStatement(indexable[Int(1)].Equal(Literal('.'))) { Return(ReadOnlySpanSnippets.Slice(local, Int(2))) },
                Return(new TernaryConditionalExpression(
                    ReadOnlySpanSnippets.Length(local).GreaterThanOrEqual(Int(4))
                        .And(indexable[Int(1)].Equal(Literal('[')))
                        .And(indexable[Int(2)].Equal(Literal('\''))
                            .Or(indexable[Int(2)].Equal(Literal('\"')))),
                    ReadOnlySpanSnippets.Slice(local, Int(3)),
                    ReadOnlySpanSnippets.Empty()))
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetFirstPropertyNameMethodProvider()
        {
            var jsonPathParameter =
                new ParameterProvider("jsonPath", FormattableStringHelpers.Empty, typeof(ReadOnlySpan<byte>));
            var bytesConsumedParameter = new ParameterProvider("bytesConsumed", FormattableStringHelpers.Empty,
                typeof(int), isOut: true);
            var signature = new MethodSignature(
                Name: "GetFirstPropertyName",
                Modifiers: _methodModifiers,
                Parameters: [jsonPathParameter, bytesConsumedParameter],
                ReturnType: typeof(string),
                Description: null,
                ReturnDescription: null);

            var declareLocal = Declare("local", typeof(ReadOnlySpan<byte>), jsonPathParameter.AsVariable(),
                out var local);
            var bytesConsumedInt = bytesConsumedParameter.As<int>();
            var indexable = new IndexableExpression(local);
            var body = new MethodBodyStatement[]
            {
                declareLocal,
                new ForStatement(bytesConsumedParameter.Assign(Int(0)),
                    bytesConsumedInt.LessThan(ReadOnlySpanSnippets.Length(local)),
                    bytesConsumedInt.Increment())
                {
                    Declare("current", typeof(byte), indexable[bytesConsumedInt], out var current),
                    new IfElseStatement(new IfStatement(current.Equal(Literal('.'))) { Break },
                        new IfStatement(current.Equal(Literal('\'')).Or(current.Equal(Literal('\"'))))
                        {
                            new IfStatement(bytesConsumedInt.Add(Literal(1))
                                .LessThan(ReadOnlySpanSnippets.Length(local))
                                .And(indexable[bytesConsumedInt.Add(Literal(1))].Equal(Literal(']')))) { Break }
                        })
                },
                MethodBodyStatement.EmptyLine,
                Declare("key", typeof(string), out var key).Terminate(),
                new IfElsePreprocessorStatement(
                    "NET6_0_OR_GREATER",
                    key.Assign(
                        Utf8Snippets.GetString(
                            ReadOnlySpanSnippets.Slice(local, Int(0), bytesConsumedParameter))).Terminate(),
                    key.Assign(
                        Utf8Snippets.GetString(
                            ReadOnlySpanSnippets.Slice(local, Int(0), bytesConsumedParameter).Invoke("ToArray"))).Terminate()),
                bytesConsumedInt.AddAndAssign(ReadOnlySpanSnippets.Length(jsonPathParameter)
                    .Minus(ReadOnlySpanSnippets.Length(local))),
                Return(key)
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetUtf8BytesMethodProvider()
        {
            var elementParameter = ScmKnownParameters.JsonElement;
            var signature = new MethodSignature(
                Name: "GetUtf8Bytes",
                Modifiers: _methodModifiers,
                Parameters: [elementParameter],
                ReturnType: typeof(BinaryData),
                Description: null,
                ReturnDescription: null);

            var body = new MethodBodyStatement[]
            {
                new IfElsePreprocessorStatement("NET9_0_OR_GREATER",
                    Return(New.Instance<BinaryData>(Static(typeof(JsonMarshal)).Invoke(nameof(JsonMarshal.GetRawUtf8Value), elementParameter).Invoke("ToArray"))),
                    Return(BinaryDataSnippets.FromString(elementParameter.As<JsonElement>().GetRawText()))),
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider[] BuildModelProxyMethods()
        {
            if (!ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsSupportsModelProxies)
            {
                return [];
            }

            return [BuildShouldReadThroughProxyMethodProvider(), BuildToWireOptionsMethodProvider()];
        }

        // System.ClientModel marks the model proxy APIs experimental, so generated code suppresses the diagnostic where it uses them.
        internal static MethodBodyStatement SuppressModelProxyDiagnostic(MethodBodyStatement statement)
            => new SuppressionStatement(
                statement,
                Literal(ModelProxyDiagnosticId),
                ScmModelProvider.ScmEvaluationTypeSuppressionJustification);

        // Creates the options a client uses for its operations from the proxies added to its client options, and keeps
        // the shared wire options when none were added so model reads and writes keep their fast paths. Libraries with
        // XML models also create the XML copy that ToXmlOptions returns for these options. The parameter is the client
        // pipeline's options type, which provides TryCreateModelReaderWriterOptions when it carries model proxies.
        private MethodProvider BuildToWireOptionsMethodProvider()
        {
            var clientOptionsParameter = new ParameterProvider(
                "clientOptions",
                FormattableStringHelpers.Empty,
                ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsType);
            var signature = new MethodSignature(
                Name: ToWireOptionsMethodName,
                Modifiers: _methodModifiers,
                Parameters: [clientOptionsParameter],
                ReturnType: typeof(ModelReaderWriterOptions),
                Description: null,
                ReturnDescription: null);

            var createOptions = new List<MethodBodyStatement>
            {
                new IfStatement(Not(clientOptionsParameter.TryCreateModelReaderWriterOptions(ModelReaderWriterOptionsSnippets.WireFormat, "options", out var options)))
                {
                    Return(WireOptionsField)
                }
            };
            if (ScmCodeModelGenerator.Instance.InputLibrary.HasXmlModelSerialization)
            {
                createOptions.Add(new IfStatement(clientOptionsParameter.TryCreateModelReaderWriterOptions(ModelReaderWriterOptionsSnippets.XmlFormat, "xmlOptions", out var xmlOptions))
                {
                    ClientXmlOptionsField.Invoke(nameof(ConditionalWeakTable<object, object>.Add), [options, xmlOptions]).Terminate()
                });
            }

            var body = new MethodBodyStatement[]
            {
                SuppressModelProxyDiagnostic(createOptions.ToArray()),
                Return(options)
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        // ShouldReadThroughProxy<T>(this ModelReaderWriterOptions options, ModelReaderWriterContext context)
        //     => options != WireOptions && options != ModelReaderWriterOptions.Json && options != ModelReaderWriterOptions.Xml
        //         && context.TryGetTypeBuilder(typeof(T), out _);
        // System.ClientModel doesn't expose whether options have proxies. Proxies can't be added to the shared Json and Xml
        // options, and clients only use WireOptions when no proxies were added, so reads with those options keep the
        // static deserializers. ModelReaderWriter can only read types the context can build, such as the library's public models.
        private MethodProvider BuildShouldReadThroughProxyMethodProvider()
        {
            var optionsParameter = new ParameterProvider("options", FormattableStringHelpers.Empty, typeof(ModelReaderWriterOptions));
            var contextParameter = new ParameterProvider("context", FormattableStringHelpers.Empty, typeof(ModelReaderWriterContext));
            var signature = new MethodSignature(
                Name: ModelSerializationExtensionsSnippets.ShouldReadThroughProxyMethodName,
                Modifiers: _methodModifiers,
                Parameters: [optionsParameter, contextParameter],
                ReturnType: typeof(bool),
                Description: null,
                ReturnDescription: null,
                GenericArguments: [_t]);

            var options = optionsParameter.As<ModelReaderWriterOptions>();
            var mayHaveProxies = options.NotEqual(WireOptionsField)
                .And(options.NotEqual(ModelReaderWriterOptionsSnippets.JsonFormatProperty))
                .And(options.NotEqual(ModelReaderWriterOptionsSnippets.XmlFormatProperty));
            var isBuildable = contextParameter.Invoke(
                nameof(ModelReaderWriterContext.TryGetTypeBuilder),
                [TypeOf(_t), Identifier("_").AsArgument(isOut: true)]);

            return new MethodProvider(signature, Return(mayHaveProxies.And(isBuildable)), this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildTryGetIndexMethodProvider()
        {
            var indexSliceParameter =
                new ParameterProvider("indexSlice", FormattableStringHelpers.Empty, typeof(ReadOnlySpan<byte>));
            var indexParameter =
                new ParameterProvider("index", FormattableStringHelpers.Empty, typeof(int), isOut: true);
            var bytesConsumedParameter = new ParameterProvider("bytesConsumed", FormattableStringHelpers.Empty,
                typeof(int), isOut: true);

            var signature = new MethodSignature(
                Name: "TryGetIndex",
                Modifiers: _methodModifiers,
                Parameters: [indexSliceParameter, indexParameter, bytesConsumedParameter],
                ReturnType: typeof(bool),
                Description: null,
                ReturnDescription: null);

            var indexable = new IndexableExpression(indexSliceParameter);

            var body = new MethodBodyStatement[]
            {
                indexParameter.AsVariable().Assign(Int(-1)).Terminate(), bytesConsumedParameter.AsVariable().Assign(Int(0)).Terminate(),
                MethodBodyStatement.EmptyLine,
                new IfStatement(ReadOnlySpanSnippets.IsEmpty(indexable).Or(indexable[Int(0)].NotEqual(Literal('['))))
                {
                    Return(False)
                },
                MethodBodyStatement.EmptyLine,
                indexable.Assign(ReadOnlySpanSnippets.Slice(indexable, Int(1))).Terminate(),
                new IfStatement(ReadOnlySpanSnippets.IsEmpty(indexable).Or(indexable[Int(0)].Equal(Literal('-'))))
                {
                    Return(False)
                },
                MethodBodyStatement.EmptyLine, Declare("indexEnd", typeof(int),
                    ReadOnlySpanSnippets.Slice(indexable, Int(1)).Invoke("IndexOf", Literal(']').CastTo(typeof(byte))), out var indexEnd),
                new IfStatement(indexEnd.LessThan(Int(0))) { Return(False) }, MethodBodyStatement.EmptyLine,
                new IfStatement(Not(Static(typeof(Utf8Parser)).Invoke(
                        "TryParse",
                        [
                            ReadOnlySpanSnippets.Slice(indexable, Int(0), indexEnd.As<int>().Add(Int(1))),
                            indexParameter.AsArgument(),
                            bytesConsumedParameter.AsArgument()
                        ])))
                {
                    Return(False)
                },
                MethodBodyStatement.EmptyLine,
                bytesConsumedParameter.AsVariable().AddAndAssign(Int(2)),
                Return(True)
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildGetRemainderMethodProvider()
        {
            var jsonPathParameter =
                new ParameterProvider("jsonPath", FormattableStringHelpers.Empty, typeof(ReadOnlySpan<byte>));
            var indexParameter = new ParameterProvider("index", FormattableStringHelpers.Empty, typeof(int));

            var signature = new MethodSignature(
                Name: "GetRemainder",
                Modifiers: _methodModifiers,
                Parameters: [jsonPathParameter, indexParameter],
                ReturnType: typeof(ReadOnlySpan<byte>),
                Description: null,
                ReturnDescription: null);
            var index = indexParameter.As<int>();
            var indexable = new IndexableExpression(jsonPathParameter);
            var body = new MethodBodyStatement[]
            {
                Return(new TernaryConditionalExpression(
                    index.GreaterThanOrEqual(
                        ReadOnlySpanSnippets.Length(jsonPathParameter)),
                    ReadOnlySpanSnippets.Empty(),
                    new TernaryConditionalExpression(
                        indexable[index].Equal(Literal('.')),
                        ReadOnlySpanSnippets.Slice(jsonPathParameter, index),
                        ReadOnlySpanSnippets.Slice(jsonPathParameter, index.Add(Int(2))))))
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }
    }
}
#pragma warning restore SCME0004
