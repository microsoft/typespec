// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

#pragma warning disable SCME0004 // FileBinaryContent is evaluation-only.
namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    public sealed partial class ModelSerializationExtensionsDefinition
    {
        private const string XmlWriterSettingsFieldName = "XmlWriterSettings";
        private const string XmlReaderSettingsFieldName = "XmlReaderSettings";
        private const string ClientXmlOptionsFieldName = "ClientXmlOptions";

        private readonly ParameterProvider _xElementParameter =
            new("element", FormattableStringHelpers.Empty, typeof(XElement));

        private readonly ParameterProvider _xmlWriterParameter =
            new("writer", FormattableStringHelpers.Empty, typeof(XmlWriter));

        private FieldProvider _xmlWriterSettingsField;
        private FieldProvider _xmlReaderSettingsField;
        private FieldProvider? _clientXmlOptionsField;

        // The XML copy of the options each client creates from its client options, keyed by the client's wire options.
        // A model that also supports JSON is read with these when it's nested in an XML payload, so it keeps the proxies.
        private FieldProvider ClientXmlOptionsField => _clientXmlOptionsField ??= new FieldProvider(
            modifiers: FieldModifiers.Private | FieldModifiers.Static | FieldModifiers.ReadOnly,
            type: typeof(ConditionalWeakTable<ModelReaderWriterOptions, ModelReaderWriterOptions>),
            name: ClientXmlOptionsFieldName,
            initializationValue: New.Instance(typeof(ConditionalWeakTable<ModelReaderWriterOptions, ModelReaderWriterOptions>)),
            enclosingType: this);

        private FieldProvider[] BuildXmlFields()
        {
            if (!ScmCodeModelGenerator.Instance.InputLibrary.HasXmlModelSerialization)
            {
                return [];
            }

            return ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsSupportsModelProxies
                ? [_xmlWriterSettingsField, _xmlReaderSettingsField, ClientXmlOptionsField]
                : [_xmlWriterSettingsField, _xmlReaderSettingsField];
        }

        private MethodProvider[] BuildXmlExtensionMethods()
        {
            if (!ScmCodeModelGenerator.Instance.InputLibrary.HasXmlModelSerialization)
            {
                return [];
            }

            return
            [
                BuildXmlGetDateTimeOffsetMethodProvider(),
                BuildXmlGetTimeSpanMethodProvider(),
                BuildXmlGetBytesFromBase64MethodProvider(),
                // Only proxy-aware nested reads use these.
                .. ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsSupportsModelProxies
                    ? [BuildXmlGetUtf8BytesMethodProvider(), BuildToXmlOptionsMethodProvider()]
                    : Array.Empty<MethodProvider>(),
                BuildXmlWriteStringValueDateTimeOffsetMethodProvider(),
                BuildXmlWriteStringValueTimeSpanMethodProvider(),
                BuildXmlWriteBase64StringValueMethodProvider(),
                BuildXmlWriteObjectValueMethodProvider()
            ];
        }

        // Re-serializes a nested element, including inherited namespace declarations, so it can be read through ModelReaderWriter.
        private MethodProvider BuildXmlGetUtf8BytesMethodProvider()
        {
            var signature = new MethodSignature(
                Name: ModelSerializationExtensionsSnippets.GetUtf8BytesMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xElementParameter],
                ReturnType: typeof(BinaryData),
                Description: null,
                ReturnDescription: null);

            var element = _xElementParameter.As<XElement>();
            var body = BinaryDataSnippets.FromString(
                element.Invoke(nameof(XElement.ToString), FrameworkEnumValue(SaveOptions.DisableFormatting)));

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        // A model that also supports JSON reports "J" for the wire format. When an XML-only parent reads it with "W",
        // its proxy-aware read must request XML explicitly while keeping the registered proxies. System.ClientModel
        // can't copy proxies into options with another format, so clients create the XML copy with their wire options;
        // other options fall back to the shared XML options.
        private MethodProvider BuildToXmlOptionsMethodProvider()
        {
            var optionsParameter = new ParameterProvider("options", FormattableStringHelpers.Empty, typeof(ModelReaderWriterOptions));
            var signature = new MethodSignature(
                Name: ModelSerializationExtensionsSnippets.ToXmlOptionsMethodName,
                Modifiers: _methodModifiers,
                Parameters: [optionsParameter],
                ReturnType: typeof(ModelReaderWriterOptions),
                Description: null,
                ReturnDescription: null);

            var options = optionsParameter.As<ModelReaderWriterOptions>();
            var body = new MethodBodyStatement[]
            {
                new IfStatement(options.Format().Equal(ModelReaderWriterOptionsSnippets.XmlFormat))
                {
                    Return(options)
                },
                Return(new TernaryConditionalExpression(
                    ClientXmlOptionsField.Invoke(
                        nameof(ConditionalWeakTable<object, object>.TryGetValue),
                        [options, new DeclarationExpression(typeof(ModelReaderWriterOptions), "xmlOptions", out var xmlOptions, isOut: true)]),
                    xmlOptions,
                    ModelReaderWriterOptionsSnippets.XmlFormatProperty))
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildXmlGetDateTimeOffsetMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getDateTimeOffsetMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xElementParameter, _formatParameter],
                ReturnType: typeof(DateTimeOffset),
                Description: null,
                ReturnDescription: null);

            var element = _xElementParameter.As<XElement>();
            var body = new SwitchExpression(
                _formatParameter,
                new SwitchCaseExpression(Literal("U"), DateTimeOffsetSnippets.FromUnixTimeSeconds(element.CastTo(typeof(long)))),
                SwitchCaseExpression.Default(TypeFormattersSnippets.ParseDateTimeOffset(element.Value(), _formatParameter)));

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildXmlGetTimeSpanMethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getTimeSpanMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xElementParameter, _formatParameter],
                ReturnType: typeof(TimeSpan),
                Description: null,
                ReturnDescription: null);

            var element = _xElementParameter.As<XElement>();
            var body = TypeFormattersSnippets.ParseTimeSpan(element.Value(), _formatParameter);

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildXmlGetBytesFromBase64MethodProvider()
        {
            var signature = new MethodSignature(
                Name: _getBytesFromBase64MethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xElementParameter, _formatParameter],
                ReturnType: typeof(byte[]),
                Description: null,
                ReturnDescription: null);

            var element = _xElementParameter.As<XElement>();
            var body = new SwitchExpression(
                _formatParameter,
                new SwitchCaseExpression(Literal("U"), TypeFormattersSnippets.FromBase64UrlString(element.Value())),
                new SwitchCaseExpression(Literal("D"), Static(typeof(Convert)).Invoke(nameof(Convert.FromBase64String), element.Value())),
                SwitchCaseExpression.Default(ThrowExpression(New.ArgumentException(_formatParameter, Literal("Format is not supported: "), true))));

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildXmlWriteStringValueDateTimeOffsetMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(DateTimeOffset));
            var signature = new MethodSignature(
                Name: WriteStringValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xmlWriterParameter, valueParameter, _formatParameter],
                ReturnType: null,
                Description: null,
                ReturnDescription: null);

            var writer = _xmlWriterParameter.As<XmlWriter>();
            var body = writer.WriteValue(TypeFormattersSnippets.ToString(valueParameter, _formatParameter));

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildXmlWriteStringValueTimeSpanMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(TimeSpan));
            var signature = new MethodSignature(
                Name: WriteStringValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xmlWriterParameter, valueParameter, _formatParameter],
                ReturnType: null,
                Description: null,
                ReturnDescription: null);

            var writer = _xmlWriterParameter.As<XmlWriter>();
            var body = writer.WriteValue(TypeFormattersSnippets.ToString(valueParameter, _formatParameter));

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildXmlWriteBase64StringValueMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(byte[]));
            var signature = new MethodSignature(
                Name: WriteBase64StringValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xmlWriterParameter, valueParameter, _formatParameter],
                ReturnType: null,
                Description: null,
                ReturnDescription: null);

            var writer = _xmlWriterParameter.As<XmlWriter>();
            var body = writer.WriteValue(TypeFormattersSnippets.ToString(valueParameter, _formatParameter));

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildXmlWriteObjectValueMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, _t);
            var optionsParameter = new ParameterProvider(
                "options",
                FormattableStringHelpers.Empty,
                new CSharpType(typeof(ModelReaderWriterOptions), isNullable: true),
                DefaultOf(new CSharpType(typeof(ModelReaderWriterOptions), isNullable: true)));
            var nameHintParameter = new ParameterProvider(
                "nameHint",
                FormattableStringHelpers.Empty,
                new CSharpType(typeof(string), isNullable: true),
                DefaultOf(new CSharpType(typeof(string), isNullable: true)));

            var signature = new MethodSignature(
                Name: WriteObjectValueMethodName,
                Modifiers: _methodModifiers,
                Parameters: [_xmlWriterParameter, valueParameter, optionsParameter, nameHintParameter],
                ReturnType: null,
                GenericArguments: [_t],
                Description: null,
                ReturnDescription: null);

            var writer = _xmlWriterParameter.As<XmlWriter>();
            ValueExpression value = valueParameter;
            var options = optionsParameter.As<ModelReaderWriterOptions>();
            ValueExpression nameHint = nameHintParameter;

            // Build the switch statement
            var persistableModelType = new CSharpType(typeof(IPersistableModel<>), _t);
            var dataVar = new VariableExpression(typeof(BinaryData), "data");

            // Create outer using scope to capture streamVar
            var outerUsing = new UsingScopeStatement(typeof(Stream), "stream", dataVar.As<BinaryData>().ToStream(), out var streamVar);

            // Create inner using scope to capture readerVar
            var innerUsing = new UsingScopeStatement(
                typeof(XmlReader),
                "reader",
                XmlReaderSnippets.Create(streamVar, new MemberExpression(null, XmlReaderSettingsFieldName)),
                out var readerVar);

            // Copies the model's element. Under a name hint, it writes the element with the prefix, namespace and namespace
            // declarations the model wrote it with, as the model's own serialization does. Otherwise, the caller has written
            // the element, so only the model's attributes are copied onto it, as generated models write nested content.
            // XmlReader reports namespace declarations as attributes in the xmlns namespace. They aren't copied: the caller's
            // element can already bind their prefixes to other namespaces, which the writer can't redefine on it and doesn't
            // let us look up. The writer declares the namespaces of the names it writes, renaming a prefix the caller's
            // element already binds differently. An xsi:type value is a qualified name, so it's written with
            // WriteQualifiedName, which binds the type's namespace as well. ReadStartElement moves past an empty element, so
            // there's no content to copy then.
            var readerTyped = readerVar.As<XmlReader>();
            var copyAttributes = new MethodBodyStatement[]
            {
                new WhileStatement(readerTyped.MoveToNextAttribute())
                {
                    new IfStatement(readerTyped.NamespaceURI().Equal(Static<XNamespace>().Property(nameof(XNamespace.Xmlns)).Property(nameof(XNamespace.NamespaceName))))
                    {
                        Continue
                    },
                    new IfStatement(readerTyped.LocalName().Equal(Literal("type"))
                        .And(readerTyped.NamespaceURI().Equal(Static<XmlSchema>().Property(nameof(XmlSchema.InstanceNamespace)))))
                    {
                        Declare("typeName", readerTyped.Value(), out ScopedApi<string> typeName),
                        Declare("separator", typeName.Invoke(nameof(string.IndexOf), Literal(':')).As<int>(), out ScopedApi<int> separator),
                        Declare(
                            "typeNamespace",
                            readerTyped.LookupNamespace(new TernaryConditionalExpression(
                                separator.LessThan(Int(0)),
                                Static<string>().Property(nameof(string.Empty)),
                                typeName.Invoke(nameof(string.Substring), Int(0), separator))),
                            out ScopedApi<string> typeNamespace),
                        new IfStatement(typeNamespace.NotEqual(Null))
                        {
                            writer.WriteStartAttribute(readerTyped.Prefix(), readerTyped.LocalName(), readerTyped.NamespaceURI()),
                            writer.WriteQualifiedName(typeName.Invoke(nameof(string.Substring), separator.Add(Int(1))), typeNamespace),
                            writer.WriteEndAttribute(),
                            Continue
                        }
                    },
                    writer.WriteAttributeString(readerTyped.Prefix(), readerTyped.LocalName(), readerTyped.NamespaceURI(), readerTyped.Value())
                },
                readerTyped.MoveToElement()
            };
            innerUsing.AddRange(
            [
                readerTyped.MoveToContent(),
                new IfElseStatement(
                    nameHint.NotEqual(Null),
                    new MethodBodyStatement[]
                    {
                        writer.WriteStartElement(readerTyped.Prefix(), nameHint, readerTyped.NamespaceURI()),
                        writer.WriteAttributes(readerTyped, True)
                    },
                    copyAttributes),
                new IfStatement(Not(readerTyped.IsEmptyElement()))
                {
                    readerTyped.ReadStartElement(),
                    new WhileStatement(readerTyped.NodeType().NotEqual(new MemberExpression(typeof(XmlNodeType), nameof(XmlNodeType.EndElement))))
                    {
                        writer.WriteNode(readerVar, True)
                    }
                },
                new IfStatement(nameHint.NotEqual(Null))
                {
                    writer.WriteEndElement()
                }
            ]);
            outerUsing.Add(innerUsing);

            // A model that also supports JSON writes JSON for the wire format, so it's written with XML options here. Clients'
            // options keep their proxies in the XML copy that ToXmlOptions returns.
            var persistableModelCase = new SwitchCaseStatement(
                Declare("persistableModel", persistableModelType, out var persistableModelVar),
                new MethodBodyStatement[]
                {
                    options.Assign(ModelSerializationExtensionsSnippets.Wire, nullCoalesce: true).Terminate(),
                    new IfStatement(options.Format().Equal(ModelReaderWriterOptionsSnippets.WireFormat)
                        .And(persistableModelVar.Invoke(nameof(IPersistableModel<object>.GetFormatFromOptions), options).NotEqual(ModelReaderWriterOptionsSnippets.XmlFormat)))
                    {
                        options.Assign(ScmCodeModelGenerator.Instance.TypeFactory.ClientPipelineApi.ClientPipelineOptionsSupportsModelProxies
                            ? options.ToXmlOptions()
                            : ModelReaderWriterOptionsSnippets.XmlFormatProperty).Terminate()
                    },
                    Declare(dataVar, ModelReaderWriterSnippets.Write(persistableModelVar, options)),
                    outerUsing,
                    Return()
                });

            var defaultCase = SwitchCaseStatement.Default(
                Throw(New.NotSupportedException(new FormattableStringExpression("Not supported type {0}", [TypeOf(_t)]))));

            var cases = new List<SwitchCaseStatement> { persistableModelCase };

            if (HasFileBinaryContentXmlModel)
            {
                var fileBinaryContentCase = new SwitchCaseStatement(
                    Declare("fileBinaryContent", typeof(FileBinaryContent), out var fileBinaryContentVar),
                    new MethodBodyStatement[]
                    {
                        writer.Invoke(WriteFileBinaryContentMethodName, fileBinaryContentVar).Terminate(),
                        Return()
                    });
                cases.Add(fileBinaryContentCase);
            }

            cases.Add(defaultCase);

            var body = new SwitchStatement(value, cases);

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }

        private MethodProvider BuildWriteFileBinaryContentXmlMethodProvider()
        {
            var valueParameter = new ParameterProvider("value", FormattableStringHelpers.Empty, typeof(FileBinaryContent));
            var signature = new MethodSignature(
                Name: WriteFileBinaryContentMethodName,
                Description: null,
                Modifiers: _methodModifiers,
                ReturnType: null,
                ReturnDescription: null,
                Parameters: [_xmlWriterParameter, valueParameter]);

            var writer = _xmlWriterParameter.As<XmlWriter>();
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

            // writer.WriteBase64(stream.GetBuffer(), 0, (int)stream.Position);
            var positionAsInt = streamScoped.Position().CastTo(typeof(int));
            var writeBase64 = writer.WriteBase64(streamScoped.GetBuffer(), Literal(0), positionAsInt);

            var body = new MethodBodyStatement[]
            {
                declareCapacity,
                declareStream,
                writeTo,
                writeBase64,
            };

            return new MethodProvider(signature, body, this, XmlDocProvider.Empty);
        }
    }
}
