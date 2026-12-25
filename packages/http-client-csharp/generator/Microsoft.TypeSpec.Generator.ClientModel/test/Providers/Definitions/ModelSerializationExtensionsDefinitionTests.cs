// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore mpfd

using System;
using System.ClientModel.Primitives;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

#pragma warning disable SCME0004 // FileBinaryContent is evaluation-only.

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.Definitions
{
    public class ModelSerializationExtensionsDefinitionTests
    {
        [Test]
        public void ValidateModelSerializationExtensionsIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();

            Assert.IsNotNull(definition);
            Assert.AreEqual("ModelSerializationExtensions", definition.Name);
            Assert.IsNotNull(definition.DeclarationModifiers);
            Assert.IsTrue(definition.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Internal));
            Assert.IsTrue(definition.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Static));
        }

        [Test]
        public void ValidateWireOptionsFieldIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var fields = definition.Fields;

            Assert.IsNotNull(fields);
            var wireOptionsField = fields.SingleOrDefault(f => f.Name == "WireOptions");
            Assert.IsNotNull(wireOptionsField, "WireOptions field should be generated");
            Assert.AreEqual(typeof(ModelReaderWriterOptions), wireOptionsField!.Type.FrameworkType);
            Assert.IsTrue(wireOptionsField.Modifiers.HasFlag(FieldModifiers.Internal));
            Assert.IsTrue(wireOptionsField.Modifiers.HasFlag(FieldModifiers.Static));
            Assert.IsTrue(wireOptionsField.Modifiers.HasFlag(FieldModifiers.ReadOnly));
            Assert.IsNotNull(wireOptionsField.InitializationValue);
        }

        [Test]
        public void ValidateJsonDocumentOptionsFieldIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var fields = definition.Fields;

            Assert.IsNotNull(fields);
            var jsonDocumentOptionsField = fields.SingleOrDefault(f => f.Name == "JsonDocumentOptions");
            Assert.IsNotNull(jsonDocumentOptionsField, "JsonDocumentOptions field should be generated");
            Assert.AreEqual(typeof(JsonDocumentOptions), jsonDocumentOptionsField!.Type.FrameworkType);
            Assert.IsTrue(jsonDocumentOptionsField.Modifiers.HasFlag(FieldModifiers.Internal));
            Assert.IsTrue(jsonDocumentOptionsField.Modifiers.HasFlag(FieldModifiers.Static));
            Assert.IsTrue(jsonDocumentOptionsField.Modifiers.HasFlag(FieldModifiers.ReadOnly));
            Assert.IsNotNull(jsonDocumentOptionsField.InitializationValue);
        }

        [Test]
        public void ValidateGetObjectMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getObjectMethod = methods.SingleOrDefault(m => m.Signature.Name == "GetObject");
            Assert.IsNotNull(getObjectMethod, "GetObject method should be generated");
            Assert.AreEqual(typeof(object), getObjectMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(getObjectMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(getObjectMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(getObjectMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(1, getObjectMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonElement), getObjectMethod.Signature.Parameters[0].Type.FrameworkType);
        }

        [Test]
        public void ValidateGetBytesFromBase64MethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getBytesMethod = methods.SingleOrDefault(m => m.Signature.Name == "GetBytesFromBase64");
            Assert.IsNotNull(getBytesMethod, "GetBytesFromBase64 method should be generated");
            Assert.AreEqual(typeof(byte[]), getBytesMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(getBytesMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(getBytesMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(getBytesMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(2, getBytesMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonElement), getBytesMethod.Signature.Parameters[0].Type.FrameworkType);
            Assert.AreEqual(typeof(string), getBytesMethod.Signature.Parameters[1].Type.FrameworkType);
        }

        [Test]
        public void ValidateGetDateTimeOffsetMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getDateTimeOffsetMethod = methods.SingleOrDefault(m => m.Signature.Name == "GetDateTimeOffset");
            Assert.IsNotNull(getDateTimeOffsetMethod, "GetDateTimeOffset method should be generated");
            Assert.AreEqual(typeof(DateTimeOffset), getDateTimeOffsetMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(getDateTimeOffsetMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(getDateTimeOffsetMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(getDateTimeOffsetMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(2, getDateTimeOffsetMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonElement), getDateTimeOffsetMethod.Signature.Parameters[0].Type.FrameworkType);
            Assert.AreEqual(typeof(string), getDateTimeOffsetMethod.Signature.Parameters[1].Type.FrameworkType);
        }

        [Test]
        public void ValidateGetTimeSpanMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getTimeSpanMethod = methods.SingleOrDefault(m => m.Signature.Name == "GetTimeSpan");
            Assert.IsNotNull(getTimeSpanMethod, "GetTimeSpan method should be generated");
            Assert.AreEqual(typeof(TimeSpan), getTimeSpanMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(getTimeSpanMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(getTimeSpanMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(getTimeSpanMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(2, getTimeSpanMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonElement), getTimeSpanMethod.Signature.Parameters[0].Type.FrameworkType);
            Assert.AreEqual(typeof(string), getTimeSpanMethod.Signature.Parameters[1].Type.FrameworkType);
        }

        [Test]
        public void ValidateGetCharMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getCharMethod = methods.SingleOrDefault(m => m.Signature.Name == "GetChar");
            Assert.IsNotNull(getCharMethod, "GetChar method should be generated");
            Assert.AreEqual(typeof(char), getCharMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(getCharMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(getCharMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(getCharMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(1, getCharMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonElement), getCharMethod.Signature.Parameters[0].Type.FrameworkType);
        }

        [Test]
        public void ValidateThrowNonNullablePropertyIsNullMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var throwMethod = methods.SingleOrDefault(m => m.Signature.Name == "ThrowNonNullablePropertyIsNull");
            Assert.IsNotNull(throwMethod, "ThrowNonNullablePropertyIsNull method should be generated");
            Assert.IsNull(throwMethod!.Signature.ReturnType);
            Assert.IsTrue(throwMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(throwMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(throwMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(1, throwMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonProperty), throwMethod.Signature.Parameters[0].Type.FrameworkType);
        }

        [Test]
        public void ValidateGetRequiredStringMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getRequiredStringMethod = methods.SingleOrDefault(m => m.Signature.Name == "GetRequiredString");
            Assert.IsNotNull(getRequiredStringMethod, "GetRequiredString method should be generated");
            Assert.AreEqual(typeof(string), getRequiredStringMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(getRequiredStringMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(getRequiredStringMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(getRequiredStringMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(1, getRequiredStringMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonElement), getRequiredStringMethod.Signature.Parameters[0].Type.FrameworkType);
        }

        [Test]
        public void ValidateGetUtf8BytesMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getUtf8BytesMethod = methods.SingleOrDefault(m => m.Signature.Name == "GetUtf8Bytes");
            Assert.IsNotNull(getUtf8BytesMethod, "GetUtf8Bytes method should be generated");
            Assert.AreEqual(typeof(BinaryData), getUtf8BytesMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(getUtf8BytesMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(getUtf8BytesMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(getUtf8BytesMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(1, getUtf8BytesMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(JsonElement), getUtf8BytesMethod.Signature.Parameters[0].Type.FrameworkType);
        }

        [Test]
        public void ValidateWriteStringValueMethodsAreGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var writeStringValueMethods = methods.Where(m => m.Signature.Name == "WriteStringValue").ToList();
            Assert.IsTrue(writeStringValueMethods.Count >= 4, "Multiple WriteStringValue methods should be generated");

            // Check DateTimeOffset version
            var dateTimeOffsetMethod = writeStringValueMethods.SingleOrDefault(m =>
                m.Signature.Parameters.Count == 3 &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(DateTimeOffset));
            Assert.IsNotNull(dateTimeOffsetMethod, "WriteStringValue for DateTimeOffset should be generated");

            // Check DateTime version
            var dateTimeMethod = writeStringValueMethods.SingleOrDefault(m =>
                m.Signature.Parameters.Count == 3 &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(DateTime));
            Assert.IsNotNull(dateTimeMethod, "WriteStringValue for DateTime should be generated");

            // Check TimeSpan version
            var timeSpanMethod = writeStringValueMethods.SingleOrDefault(m =>
                m.Signature.Parameters.Count == 3 &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(TimeSpan));
            Assert.IsNotNull(timeSpanMethod, "WriteStringValue for TimeSpan should be generated");

            // Check char version
            var charMethod = writeStringValueMethods.SingleOrDefault(m =>
                m.Signature.Parameters.Count == 2 &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(char));
            Assert.IsNotNull(charMethod, "WriteStringValue for char should be generated");
        }

        [Test]
        public void ValidateWriteBase64StringValueMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var writeBase64Method = methods.SingleOrDefault(m =>
                m.Signature.Name == "WriteBase64StringValue" &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(byte[]));
            Assert.IsNotNull(writeBase64Method, "WriteBase64StringValue method should be generated");
            Assert.IsNull(writeBase64Method!.Signature.ReturnType);
            Assert.IsTrue(writeBase64Method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(writeBase64Method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(writeBase64Method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(3, writeBase64Method.Signature.Parameters.Count);
            Assert.AreEqual(typeof(byte[]), writeBase64Method.Signature.Parameters[1].Type.FrameworkType);
            Assert.AreEqual(typeof(string), writeBase64Method.Signature.Parameters[2].Type.FrameworkType);
        }

        [Test]
        public void ValidateWriteBase64StringValueBinaryDataMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var writeBase64Method = definition.Methods.SingleOrDefault(m =>
                m.Signature.Name == "WriteBase64StringValue" &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(BinaryData));

            Assert.IsNotNull(writeBase64Method, "WriteBase64StringValue for BinaryData should be generated");

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition,
                name => name is "WriteBase64StringValue" or "WriteBase64UrlStringValue"));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateWriteNumberValueMethodIsGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var writeNumberMethod = methods.SingleOrDefault(m => m.Signature.Name == "WriteNumberValue");
            Assert.IsNotNull(writeNumberMethod, "WriteNumberValue method should be generated");
            Assert.IsNull(writeNumberMethod!.Signature.ReturnType);
            Assert.IsTrue(writeNumberMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(writeNumberMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(writeNumberMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(3, writeNumberMethod.Signature.Parameters.Count);
            Assert.AreEqual(typeof(DateTimeOffset), writeNumberMethod.Signature.Parameters[1].Type.FrameworkType);
            Assert.AreEqual(typeof(string), writeNumberMethod.Signature.Parameters[2].Type.FrameworkType);
        }

        [Test]
        public void ValidateWriteObjectValueMethodsAreGenerated()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var writeObjectValueMethods = methods.Where(m => m.Signature.Name == "WriteObjectValue").ToList();
            Assert.AreEqual(2, writeObjectValueMethods.Count, "Two WriteObjectValue methods should be generated");

            // Check non-generic version
            var nonGenericMethod = writeObjectValueMethods.SingleOrDefault(m =>
                m.Signature.GenericArguments == null || m.Signature.GenericArguments.Count == 0);
            Assert.IsNotNull(nonGenericMethod, "Non-generic WriteObjectValue method should be generated");
            Assert.AreEqual(typeof(object), nonGenericMethod!.Signature.Parameters[1].Type.FrameworkType);

            // Check generic version
            var genericMethod = writeObjectValueMethods.SingleOrDefault(m =>
                m.Signature.GenericArguments != null && m.Signature.GenericArguments.Count == 1);
            Assert.IsNotNull(genericMethod, "Generic WriteObjectValue method should be generated");
        }

        [Test]
        public void ValidateAllMethodsHaveCorrectModifiers()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            Assert.IsTrue(methods.Count > 0, "Methods should be generated");

            foreach (var method in methods)
            {
                Assert.IsTrue(method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public),
                    $"Method {method.Signature.Name} should be public");
                Assert.IsTrue(method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static),
                    $"Method {method.Signature.Name} should be static");
                Assert.IsTrue(method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension),
                    $"Method {method.Signature.Name} should be extension");
            }
        }

        [Test]
        public void ValidateSliceToStartOfPropertyName()
        {
            MockHelpers.LoadMockGenerator(inputModels: () => [InputFactory.Model("dynamicModel", isDynamicModel: true)]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var method = methods.SingleOrDefault(m => m.Signature.Name == "SliceToStartOfPropertyName");
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateGetUtf8Bytes()
        {
            MockHelpers.LoadMockGenerator(inputModels: () => [InputFactory.Model("dynamicModel", isDynamicModel: true)]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var method = methods.SingleOrDefault(m => m.Signature.Name == "GetUtf8Bytes");
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateGetFirstPropertyName()
        {
            MockHelpers.LoadMockGenerator(inputModels: () => [InputFactory.Model("dynamicModel", isDynamicModel: true)]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var method = methods.SingleOrDefault(m => m.Signature.Name == "GetFirstPropertyName");
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateTryGetIndex()
        {
            MockHelpers.LoadMockGenerator(inputModels: () => [InputFactory.Model("dynamicModel", isDynamicModel: true)]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var method = methods.SingleOrDefault(m => m.Signature.Name == "TryGetIndex");
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateGetJsonPatchPath()
        {
            MockHelpers.LoadMockGenerator(inputModels: () => [InputFactory.Model("dynamicModel", isDynamicModel: true)]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var method = methods.SingleOrDefault(m => m.Signature.Name == "GetJsonPatchPath");
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateGetJsonPatchPathIsNotGeneratedWithoutDynamicModels()
        {
            MockHelpers.LoadMockGenerator(inputModels: () => [InputFactory.Model("model")]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            Assert.IsFalse(methods.Any(m => m.Signature.Name == "GetJsonPatchPath"));
        }

        [Test]
        public void ValidateGetRemainder()
        {
            MockHelpers.LoadMockGenerator(inputModels: () => [InputFactory.Model("dynamicModel", isDynamicModel: true)]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var method = methods.SingleOrDefault(m => m.Signature.Name == "GetRemainder");
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateXmlGetDateTimeOffsetMethodIsGenerated()
        {
            // Create a model with XML usage to enable XML extension methods
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getDateTimeOffsetMethods = methods.Where(m => m.Signature.Name == "GetDateTimeOffset").ToList();
            Assert.IsTrue(getDateTimeOffsetMethods.Count >= 2, "GetDateTimeOffset methods should include both JsonElement and XElement versions");

            // Check XElement version
            var xElementMethod = getDateTimeOffsetMethods.SingleOrDefault(m =>
                m.Signature.Parameters.Count == 2 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XElement));
            Assert.IsNotNull(xElementMethod, "GetDateTimeOffset for XElement should be generated");
            Assert.AreEqual(typeof(DateTimeOffset), xElementMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(typeof(string), xElementMethod.Signature.Parameters[1].Type.FrameworkType);
        }

        [Test]
        public void ValidateXmlGetTimeSpanMethodIsGenerated()
        {
            // Create a model with XML usage to enable XML extension methods
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getTimeSpanMethods = methods.Where(m => m.Signature.Name == "GetTimeSpan").ToList();
            Assert.IsTrue(getTimeSpanMethods.Count >= 2, "GetTimeSpan methods should include both JsonElement and XElement versions");

            // Check XElement version
            var xElementMethod = getTimeSpanMethods.SingleOrDefault(m =>
                m.Signature.Parameters.Count == 2 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XElement));
            Assert.IsNotNull(xElementMethod, "GetTimeSpan for XElement should be generated");
            Assert.AreEqual(typeof(TimeSpan), xElementMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(typeof(string), xElementMethod.Signature.Parameters[1].Type.FrameworkType);
        }

        [Test]
        public void ValidateXmlGetBytesFromBase64MethodIsGenerated()
        {
            // Create a model with XML usage to enable XML extension methods
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var getBytesFromBase64Methods = methods.Where(m => m.Signature.Name == "GetBytesFromBase64").ToList();
            Assert.IsTrue(getBytesFromBase64Methods.Count >= 2, "GetBytesFromBase64 methods should include both JsonElement and XElement versions");

            // Check XElement version
            var xElementMethod = getBytesFromBase64Methods.SingleOrDefault(m =>
                m.Signature.Parameters.Count == 2 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XElement));
            Assert.IsNotNull(xElementMethod, "GetBytesFromBase64 for XElement should be generated");
            Assert.AreEqual(typeof(byte[]), xElementMethod!.Signature.ReturnType?.FrameworkType);
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(xElementMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(typeof(string), xElementMethod.Signature.Parameters[1].Type.FrameworkType);
        }

        [Test]
        public void ValidateXmlWriteStringValueMethodIsGenerated()
        {
            // Create a model with XML usage to enable XML extension methods
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var writeStringValueMethods = methods
                .Where(m => m.Signature.Name == "WriteStringValue"
                    && m.Signature.Parameters.FirstOrDefault(p => p.Type.Equals(typeof(XmlWriter))) != null).ToList();
            Assert.IsTrue(writeStringValueMethods.Count == 2);

            var xmlWriterDateTimeOverload = writeStringValueMethods.FirstOrDefault(m =>
                m.Signature.Parameters.Count == 3 &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(DateTimeOffset));
            Assert.IsNotNull(xmlWriterDateTimeOverload);

            var xmlWriterTimeSpanOverload = writeStringValueMethods.FirstOrDefault(m =>
                m.Signature.Parameters.Count == 3 &&
                m.Signature.Parameters[1].Type.FrameworkType == typeof(TimeSpan));
            Assert.IsNotNull(xmlWriterTimeSpanOverload);
        }

        [Test]
        public void ValidateXmlWriteObjectValueMethodIsGenerated()
        {
            // Create a model with XML usage to enable XML extension methods
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var writeStringValueMethods = methods
                .Where(m => m.Signature.Name == "WriteObjectValue"
                    && m.Signature.Parameters.FirstOrDefault(p => p.Type.Equals(typeof(XmlWriter))) != null).ToList();
            Assert.IsTrue(writeStringValueMethods.Count == 1);
        }

        // Snapshot of the GetUtf8Bytes overloads; the XElement overload re-serializes nested XML models so they can be
        // read through ModelReaderWriter proxies.
        [Test]
        public void ValidateGetUtf8BytesMethodsWithXmlModels()
        {
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == "GetUtf8Bytes"));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateXmlWriteBase64StringVAlueMethodIsGenerated()
        {
            // Create a model with XML usage to enable XML extension methods
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);
            var writeStringValueMethods = methods
                .Where(m => m.Signature.Name == "WriteBase64StringValue"
                    && m.Signature.Parameters.FirstOrDefault(p => p.Type.Equals(typeof(XmlWriter))) != null).ToList();
            Assert.IsTrue(writeStringValueMethods.Count == 1);
        }

        [Test]
        public void ValidateXmlMethodsAreNotGeneratedWhenNoXmlSupport()
        {
            // Load generator without any XML models
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);

            // Verify that no XElement methods are generated
            var xElementMethods = methods.Where(m =>
                m.Signature.Parameters.Count > 0 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XElement)).ToList();
            Assert.AreEqual(0, xElementMethods.Count, "No XElement methods should be generated when library doesn't support XML");
        }

        [Test]
        public void ValidateXmlMethodsAreNotGeneratedWhenOnlyEnumHasXmlUsage()
        {
            // An Xml-usage enum on its own must not enable the XML extension methods.
            // Enums do not implement IPersistableModel and are not registered with the
            // ModelReaderWriterContext, so generating WriteObjectValue (which references
            // the context) would cause the source generator to fail.
            var xmlEnum = InputFactory.StringEnum(
                "TestXmlEnum",
                [("Value1", "value1")],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml);
            MockHelpers.LoadMockGenerator(inputEnums: () => [xmlEnum]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);

            // No XmlWriter WriteObjectValue method should be generated.
            var xmlWriteObjectValueMethods = methods.Where(m =>
                m.Signature.Name == "WriteObjectValue" &&
                m.Signature.Parameters.FirstOrDefault(p => p.Type.Equals(typeof(XmlWriter))) != null).ToList();
            Assert.AreEqual(0, xmlWriteObjectValueMethods.Count, "No XML WriteObjectValue method should be generated when only an enum has XML usage");

            // No XElement methods should be generated either.
            var xElementMethods = methods.Where(m =>
                m.Signature.Parameters.Count > 0 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XElement)).ToList();
            Assert.AreEqual(0, xElementMethods.Count, "No XElement methods should be generated when only an enum has XML usage");
        }

        [Test]
        public void ValidateXmlMethodsAreNotGeneratedWhenOnlyExceptionModelHasXmlUsage()
        {
            // Models with Exception usage are error models and are not generated with
            // MRW serialization, so an Xml-usage exception model on its own must not
            // enable the XML extension methods (e.g. WriteObjectValue), which reference
            // the ModelReaderWriterContext.
            var xmlExceptionModel = InputFactory.Model(
                "TestXmlExceptionModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml | InputModelTypeUsage.Exception,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlExceptionModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var methods = definition.Methods;

            Assert.IsNotNull(methods);

            // No XmlWriter WriteObjectValue method should be generated.
            var xmlWriteObjectValueMethods = methods.Where(m =>
                m.Signature.Name == "WriteObjectValue" &&
                m.Signature.Parameters.FirstOrDefault(p => p.Type.Equals(typeof(XmlWriter))) != null).ToList();
            Assert.AreEqual(0, xmlWriteObjectValueMethods.Count, "No XML WriteObjectValue method should be generated when only an exception model has XML usage");

            // No XElement methods should be generated either.
            var xElementMethods = methods.Where(m =>
                m.Signature.Parameters.Count > 0 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XElement)).ToList();
            Assert.AreEqual(0, xElementMethods.Count, "No XElement methods should be generated when only an exception model has XML usage");
        }

        // Verifies the WriteFileBinaryContent extension is emitted when a Json-usage model has a FileBinaryContent property.
        [Test]
        public void ValidateWriteFileBinaryContentMethodIsGeneratedWhenJsonModelHasFileBinaryContent()
        {
            var jsonFileModel = InputFactory.Model(
                "TestFileModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("file", InputFactory.FileType(), isRequired: true)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [jsonFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var method = definition.Methods.SingleOrDefault(m => m.Signature.Name == "WriteFileBinaryContent");
            Assert.IsNotNull(method, "WriteFileBinaryContent should be generated for Json-usage models containing a FileBinaryContent property.");
            Assert.IsTrue(method!.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(2, method.Signature.Parameters.Count);
            Assert.AreEqual(typeof(Utf8JsonWriter), method.Signature.Parameters[0].Type.FrameworkType);
            Assert.AreEqual(typeof(System.ClientModel.FileBinaryContent), method.Signature.Parameters[1].Type.FrameworkType);
        }

        // Verifies the WriteFileBinaryContent extension is NOT emitted when no Json-usage model carries a FileBinaryContent property.
        [Test]
        public void ValidateWriteFileBinaryContentMethodIsNotGeneratedWhenNoJsonFileBinaryContent()
        {
            // Multipart-only model with a file part should not trigger the JSON helper.
            var mpfdFileModel = InputFactory.Model(
                "MultiPartRequest",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.MultipartFormData,
                properties:
                [
                    InputFactory.Property(
                        "profileImage",
                        InputFactory.FileType(),
                        isRequired: true,
                        serializationOptions: InputFactory.Serialization.Options(
                            multipart: InputFactory.Serialization.Multipart("profileImage", isFilePart: true)))
                ]);
            MockHelpers.LoadMockGenerator(inputModels: () => [mpfdFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            Assert.IsNull(
                definition.Methods.SingleOrDefault(m => m.Signature.Name == "WriteFileBinaryContent"),
                "WriteFileBinaryContent should not be generated when only multipart models carry FileBinaryContent.");
            Assert.IsEmpty(
                definition.DisabledFileWarnings,
                "No file-level suppression should be emitted when no Json-usage model carries FileBinaryContent.");
        }

        // Snapshot of the generated WriteFileBinaryContent extension method body.
        [Test]
        public void ValidateWriteFileBinaryContentMethod()
        {
            var jsonFileModel = InputFactory.Model(
                "TestFileModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("file", InputFactory.FileType(), isRequired: true)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [jsonFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var method = definition.Methods.SingleOrDefault(m => m.Signature.Name == "WriteFileBinaryContent");
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // Snapshot of the helper that decides whether nested models are read through ModelReaderWriter:
        // only with options that may have proxies, and when the context can build the requested type.
        [Test]
        public void ValidateShouldReadThroughProxyMethod()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var helper = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == "ShouldReadThroughProxy")).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), helper.Content);
        }

        // Snapshot of the helper that reads dual-format nested models with the XML copy of the client's options.
        [Test]
        public void ValidateToXmlOptionsMethod()
        {
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var file = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == "ToXmlOptions")).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // Clients build their options from the configured model proxies once, keeping the shared wire options
        // when none are configured.
        [Test]
        public void ValidateToWireOptionsMethod()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            var file = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == "ToWireOptions")).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
            Assert.IsFalse(definition.Fields.Any(f => f.Name == "ClientXmlOptions"));
        }

        // Libraries with XML models also create the XML copy of the client's options, which ToXmlOptions returns.
        [Test]
        public void ValidateToWireOptionsMethodWithXmlModels()
        {
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var file = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == "ToWireOptions")).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);

            var clientXmlOptions = definition.Fields.SingleOrDefault(f => f.Name == "ClientXmlOptions");
            Assert.IsNotNull(clientXmlOptions);
            Assert.IsTrue(clientXmlOptions?.Type.Equals(typeof(ConditionalWeakTable<ModelReaderWriterOptions, ModelReaderWriterOptions>)));
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Static | FieldModifiers.ReadOnly, clientXmlOptions?.Modifiers);
        }

        // Pipelines whose client options don't carry model proxies get none of the model proxy helpers, and WriteObjectValue
        // writes models directly, as it did before model proxies.
        [Test]
        public void ModelProxyHelpersAreNotGeneratedWithoutModelProxies()
        {
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel], clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            var definition = new ModelSerializationExtensionsDefinition();
            var methodNames = definition.Methods.Select(m => m.Signature.Name).ToArray();
            CollectionAssert.IsNotEmpty(methodNames);
            foreach (var helper in new[] { "ToWireOptions", "ShouldReadThroughProxy", "ToXmlOptions" })
            {
                CollectionAssert.DoesNotContain(methodNames, helper);
            }
            Assert.IsFalse(definition.Methods.Any(m => m.Signature.Name == "GetUtf8Bytes" && m.Signature.Parameters[0].Type.Equals(typeof(XElement))));
            Assert.IsFalse(definition.Fields.Any(f => f.Name == "ClientXmlOptions"));

            var writeObjectValue = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == "WriteObjectValue")).Write().Content;
            StringAssert.Contains("jsonModel.Write(writer, (options ?? global::Sample.ModelSerializationExtensions.WireOptions));", writeObjectValue);
            StringAssert.DoesNotContain("ResolveProxy", writeObjectValue);
        }

        // Snapshot of the WriteObjectValue<T> switch — verifies nested JSON models resolve registered proxies
        // and keep writing the model directly when none are registered.
        [Test]
        public void ValidateWriteObjectValueResolvesModelProxies()
        {
            MockHelpers.LoadMockGenerator();

            var definition = new ModelSerializationExtensionsDefinition();
            Assert.IsTrue(definition.Methods.Any(m => m.Signature.Name == "WriteObjectValue" && m.Signature.GenericArguments?.Count > 0));

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == "WriteObjectValue"));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // Snapshot of the WriteObjectValue<T> switch — verifies the FileBinaryContent case is emitted.
        [Test]
        public void ValidateWriteObjectValueIncludesFileBinaryContentCase()
        {
            var jsonFileModel = InputFactory.Model(
                "TestFileModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("file", InputFactory.FileType(), isRequired: true)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [jsonFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            // The generic WriteObjectValue<T> overload contains the FBC case.
            var method = definition.Methods
                .Where(m => m.Signature.Name == "WriteObjectValue" && m.Signature.GenericArguments?.Count > 0)
                .SingleOrDefault();
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(definition, name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // Verifies the WriteFileBinaryContent XML extension is emitted when an Xml-usage model has a FileBinaryContent property.
        [Test]
        public void ValidateWriteFileBinaryContentXmlMethodIsGeneratedWhenXmlModelHasFileBinaryContent()
        {
            var xmlFileModel = InputFactory.Model(
                "TestFileModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property(
                    "file",
                    InputFactory.FileType(),
                    isRequired: true,
                    serializationOptions: InputFactory.Serialization.Options(xml: InputFactory.Serialization.Xml("file")))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var method = definition.Methods.SingleOrDefault(m =>
                m.Signature.Name == "WriteFileBinaryContent" &&
                m.Signature.Parameters.Count > 0 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XmlWriter));
            Assert.IsNotNull(method, "XML WriteFileBinaryContent should be generated for Xml-usage models containing a FileBinaryContent property.");
            Assert.IsTrue(method!.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            Assert.IsTrue(method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Extension));
            Assert.AreEqual(2, method.Signature.Parameters.Count);
            Assert.AreEqual(typeof(XmlWriter), method.Signature.Parameters[0].Type.FrameworkType);
            Assert.AreEqual(typeof(System.ClientModel.FileBinaryContent), method.Signature.Parameters[1].Type.FrameworkType);
        }

        // Verifies the WriteFileBinaryContent XML extension is NOT emitted when no Xml-usage model carries a FileBinaryContent property.
        [Test]
        public void ValidateWriteFileBinaryContentXmlMethodIsNotGeneratedWhenNoXmlFileBinaryContent()
        {
            // Json-only model with a FileBinaryContent property should NOT trigger the XML helper.
            var jsonFileModel = InputFactory.Model(
                "TestFileModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("file", InputFactory.FileType(), isRequired: true)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [jsonFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            Assert.IsNull(
                definition.Methods.SingleOrDefault(m =>
                    m.Signature.Name == "WriteFileBinaryContent" &&
                    m.Signature.Parameters.Count > 0 &&
                    m.Signature.Parameters[0].Type.FrameworkType == typeof(XmlWriter)),
                "XML WriteFileBinaryContent should not be generated when only Json-usage models carry FileBinaryContent.");
        }

        // Snapshot of the generated XML WriteFileBinaryContent extension method body.
        [Test]
        public void ValidateWriteFileBinaryContentXmlMethod()
        {
            var xmlFileModel = InputFactory.Model(
                "TestFileModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property(
                    "file",
                    InputFactory.FileType(),
                    isRequired: true,
                    serializationOptions: InputFactory.Serialization.Options(xml: InputFactory.Serialization.Xml("file")))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            var method = definition.Methods.SingleOrDefault(m =>
                m.Signature.Name == "WriteFileBinaryContent" &&
                m.Signature.Parameters.Count > 0 &&
                m.Signature.Parameters[0].Type.FrameworkType == typeof(XmlWriter));
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(
                definition,
                name => name == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // Snapshot of the XML WriteObjectValue<T> switch — verifies the FileBinaryContent case is emitted.
        [Test]
        public void ValidateWriteObjectValueXmlIncludesFileBinaryContentCase()
        {
            var xmlFileModel = InputFactory.Model(
                "TestFileModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property(
                    "file",
                    InputFactory.FileType(),
                    isRequired: true,
                    serializationOptions: InputFactory.Serialization.Options(xml: InputFactory.Serialization.Xml("file")))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlFileModel]);

            var definition = new ModelSerializationExtensionsDefinition();
            // The XML generic WriteObjectValue<T> overload (first param is XmlWriter) contains the FBC case.
            var method = definition.Methods
                .Where(m => m.Signature.Name == "WriteObjectValue" &&
                            m.Signature.GenericArguments?.Count > 0 &&
                            m.Signature.Parameters.Count > 0 &&
                            m.Signature.Parameters[0].Type.FrameworkType == typeof(XmlWriter))
                .SingleOrDefault();
            Assert.IsNotNull(method);

            var writer = new TypeProviderWriter(new FilteredMethodsTypeProvider(
                definition,
                m => m == method!.Signature.Name));
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // Pipelines whose options don't carry model proxies have no XML copy of the options, so models that also support
        // JSON are written with the shared XML options when nested in XML.
        [Test]
        public void ValidateWriteObjectValueXmlWithoutModelProxies()
        {
            var xmlModel = InputFactory.Model(
                "TestXmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel], clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            var method = new ModelSerializationExtensionsDefinition().Methods.Single(m =>
                m.Signature.Name == "WriteObjectValue" && m.Signature.Parameters[0].Type.Equals(typeof(XmlWriter)));
            using var writer = new CodeWriter();
            writer.WriteMethod(method);

            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }
    }
}
#pragma warning restore SCME0004
