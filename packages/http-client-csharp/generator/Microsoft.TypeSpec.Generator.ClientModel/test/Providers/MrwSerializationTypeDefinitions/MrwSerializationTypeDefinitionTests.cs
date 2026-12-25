// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Microsoft.TypeSpec.Generator.Utilities;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.MrwSerializationTypeDefinitions
{
    internal class MrwSerializationTypeDefinitionTests
    {
        internal static (ModelProvider Model, MrwSerializationTypeDefinition Serialization) CreateModelAndSerialization(InputModelType inputModel, bool isRootInput = true, bool isRootOutput = true, ClientPipelineApi? clientPipelineApi = null)
        {
            MockHelpers.LoadMockGenerator();
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType && typeProvider is ModelProvider modelProvider ? [new MrwSerializationTypeDefinition(modelType, modelProvider)] : [],
                clientPipelineApi: clientPipelineApi);
            if (isRootInput)
            {
                generator.Object.TypeFactory.RootInputModels.Add(inputModel);
            }
            if (isRootOutput)
            {
                generator.Object.TypeFactory.RootOutputModels.Add(inputModel);
            }

            var serializations = model!.SerializationProviders;

            Assert.AreEqual(1, serializations.Count);
            Assert.IsInstanceOf<MrwSerializationTypeDefinition>(serializations[0]);

            return ((model as ModelProvider)!, (MrwSerializationTypeDefinition)serializations[0]);
        }

        [Test]
        public void TestBuildImplements()
        {
            // mock the model type provider
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);

            var interfaces = serialization.Implements;

            Assert.IsNotNull(interfaces);
            Assert.AreEqual(1, interfaces.Count);

            var expectedJsonModelTInterface = new CSharpType(typeof(IJsonModel<>), model.Type);

            Assert.That(interfaces.Any(i => i.Equals(expectedJsonModelTInterface)));
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, true)]
        [TestCase(true, true, false)]
        public void DeserializationOnlyInitializesTrackedPresence(bool hasProperty, bool isNullable, bool isRequired)
        {
            var inputModel = InputFactory.Model("model", properties: hasProperty
                ? [InputFactory.Property("text", isNullable ? new InputNullableType(InputPrimitiveType.String) : InputPrimitiveType.String, isRequired: isRequired)]
                : []);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var returnStatement = (ExpressionStatement)serialization.BuildDeserializationMethod().BodyStatements!.Last();
            var newInstance = (NewInstanceExpression)((KeywordExpression)returnStatement.Expression).Expression!;

            if (hasProperty && isNullable && !isRequired)
            {
                var presence = ClientModel.Providers.ScmModelProvider.GetNullablePropertyPresence(model.Properties.Single());
                Assert.That(newInstance.InitExpression, Is.Not.Null);
                Assert.That(newInstance.InitExpression!.Values.Keys, Is.EqualTo(new[] { presence!.AsValueExpression }));
            }
            else
            {
                Assert.That(newInstance.InitExpression, Is.Null);
            }
        }

        [Test]
        public void SerializationUsesOptionalIsDefinedWithPresence(
            [Values(false, true)] bool isValueType,
            [Values(false, true)] bool isReadOnly,
            [Values(false, true)] bool isDynamic)
        {
            var inputModel = InputFactory.Model("model", isDynamicModel: isDynamic, properties:
                [InputFactory.Property("value", new InputNullableType(isValueType ? InputPrimitiveType.Int32 : InputPrimitiveType.String),
                    isReadOnly: isReadOnly)]);
            var (_, serialization) = CreateModelAndSerialization(inputModel);
            var code = serialization.BuildJsonModelWriteCoreMethod().BodyStatements!.ToDisplayString();

            StringAssert.Contains("Optional.IsDefined(Value, _valueIsDefined)", code);
            StringAssert.DoesNotContain("_valueIsDefined ||", code);
        }

        // This test validates the json model serialization write method is built correctly
        [TestCase(true)]
        [TestCase(false)]
        public void TestBuildJsonModelWriteCoreMethod(bool isStruct)
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: isStruct);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildJsonModelWriteCoreMethod();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("JsonModelWriteCore", methodSignature?.Name);
            Assert.IsNull(methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            Assert.IsNull(methodSignature?.ReturnType);

            // Check method modifiers
            MethodSignatureModifiers expectedModifiers;
            if (isStruct)
            {
                expectedModifiers = MethodSignatureModifiers.Private;
            }
            else
            {
                expectedModifiers = MethodSignatureModifiers.Protected;
                if (model.Type.BaseType != null)
                {
                    expectedModifiers |= MethodSignatureModifiers.Override;
                }
                else
                {
                    expectedModifiers |= MethodSignatureModifiers.Virtual;
                }
            }

            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");

            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNotNull(methodBody);
        }

        // This test validates the json model serialization write method object declaration is built correctly
        [Test]
        public void TestBuildJsonModelWriteMethodObjectDeclaration()
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: true);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildJsonModelWriteMethodObjectDeclaration();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Write", methodSignature?.Name);

            var explicitInterface = new CSharpType(typeof(IJsonModel<object>));
            Assert.AreEqual(explicitInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            Assert.IsNull(methodSignature?.ReturnType);

            // Check method modifiers
            var expectedModifiers = MethodSignatureModifiers.None;
            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");


            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNull(methodBody);
            var bodyExpression = method?.BodyExpression as InvokeMethodExpression;
            Assert.IsNotNull(bodyExpression);
            Assert.AreEqual("Write", bodyExpression?.MethodName);
            Assert.IsNotNull(bodyExpression?.InstanceReference);
            Assert.AreEqual(2, bodyExpression?.Arguments.Count);
        }

        // This test validates the json model deserialization create method is built correctly
        [Test]
        public void TestBuildJsonModelCreateMethod()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildJsonModelCreateMethod();

            Assert.IsNotNull(method);

            var expectedJsonInterface = new CSharpType(typeof(IJsonModel<>), model.Type);
            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Create", methodSignature?.Name);
            Assert.AreEqual(expectedJsonInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            var expectedReturnType = expectedJsonInterface.Arguments[0];
            Assert.AreEqual(expectedReturnType, methodSignature?.ReturnType);

            var invocationExpression = method!.BodyExpression;
            Assert.IsNotNull(invocationExpression);
            Assert.AreEqual("this.JsonModelCreateCore(ref reader, options)", invocationExpression!.ToDisplayString());
        }

        // This test validates the json model serialization create core method is built correctly
        [TestCase(true)]
        [TestCase(false)]
        public void TestBuildJsonModelCreateCoreMethod(bool isStruct)
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: isStruct);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildJsonModelCreateCoreMethod();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("JsonModelCreateCore", methodSignature?.Name);
            Assert.IsNull(methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            Assert.AreEqual(model.Type, methodSignature?.ReturnType);

            // Check method modifiers
            MethodSignatureModifiers expectedModifiers;
            if (isStruct)
            {
                expectedModifiers = MethodSignatureModifiers.Private;
            }
            else
            {
                expectedModifiers = MethodSignatureModifiers.Protected;
                if (model.Type.BaseType != null)
                {
                    expectedModifiers |= MethodSignatureModifiers.Override;
                }
                else
                {
                    expectedModifiers |= MethodSignatureModifiers.Virtual;
                }
            }

            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");

            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNotNull(methodBody);
        }

        // This test validates the JsonModel serialization create method object declaration is built correctly
        [Test]
        public void TestBuildJsonModelCreateMethodObjectDeclaration()
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: true);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildJsonModelCreateMethodObjectDeclaration();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Create", methodSignature?.Name);

            var explicitInterface = new CSharpType(typeof(IJsonModel<object>));
            Assert.AreEqual(explicitInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            Assert.AreEqual(new CSharpType(typeof(object)), methodSignature?.ReturnType);

            // Check method modifiers
            var expectedModifiers = MethodSignatureModifiers.None;
            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");


            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNull(methodBody);
            var bodyExpression = method?.BodyExpression as InvokeMethodExpression;
            Assert.IsNotNull(bodyExpression);
            Assert.AreEqual("Create", bodyExpression?.MethodName);
            Assert.IsNotNull(bodyExpression?.InstanceReference);
            Assert.AreEqual(2, bodyExpression?.Arguments.Count);
        }


        // This test validates the PersistableModel serialization write method is built correctly
        [Test]
        public void TestBuildPersistableModelWriteMethod()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelWriteMethod();

            Assert.IsNotNull(method);

            var expectedJsonInterface = new CSharpType(typeof(IPersistableModel<object>), model.Type);
            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Write", methodSignature?.Name);
            Assert.AreEqual(expectedJsonInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(1, methodSignature?.Parameters.Count);
            var expectedReturnType = new CSharpType(typeof(BinaryData));
            Assert.AreEqual(expectedReturnType, methodSignature?.ReturnType);
        }

        // This test validates the persistable model serialization write core method is built correctly
        [TestCase(true)]
        [TestCase(false)]
        public void TestBuildPersistableModelWriteCoreMethod(bool isStruct)
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: isStruct);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelWriteCoreMethod();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("PersistableModelWriteCore", methodSignature?.Name);
            Assert.IsNull(methodSignature?.ExplicitInterface);
            Assert.AreEqual(1, methodSignature?.Parameters.Count);
            Assert.AreEqual(new CSharpType(typeof(BinaryData)), methodSignature?.ReturnType);

            // Check method modifiers
            // Check method modifiers
            MethodSignatureModifiers expectedModifiers;
            if (isStruct)
            {
                expectedModifiers = MethodSignatureModifiers.Private;
            }
            else
            {
                expectedModifiers = MethodSignatureModifiers.Protected;
                if (model.Type.BaseType != null)
                {
                    expectedModifiers |= MethodSignatureModifiers.Override;
                }
                else
                {
                    expectedModifiers |= MethodSignatureModifiers.Virtual;
                }
            }

            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");

            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNotNull(methodBody);
        }

        // This test validates the PersistableModel serialization write method object declaration is built correctly
        [Test]
        public void TestBuildPersistableModelWriteMethodObjectDeclaration()
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: true);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelWriteMethodObjectDeclaration();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Write", methodSignature?.Name);

            var explicitInterface = new CSharpType(typeof(IPersistableModel<object>));
            Assert.AreEqual(explicitInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(1, methodSignature?.Parameters.Count);
            Assert.AreEqual(new CSharpType(typeof(BinaryData)), methodSignature?.ReturnType);

            // Check method modifiers
            var expectedModifiers = MethodSignatureModifiers.None;
            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");


            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNull(methodBody);
            var bodyExpression = method?.BodyExpression as InvokeMethodExpression;
            Assert.IsNotNull(bodyExpression);
            Assert.AreEqual("Write", bodyExpression?.MethodName);
            Assert.IsNotNull(bodyExpression?.InstanceReference);
            Assert.AreEqual(1, bodyExpression?.Arguments.Count);
        }

        // This test validates the PersistableModel serialization create method is built correctly
        [Test]
        public void TestBuildPersistableModelCreateMethod()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelCreateMethod();

            Assert.IsNotNull(method);

            var expectedJsonInterface = new CSharpType(typeof(IPersistableModel<object>), model.Type);
            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Create", methodSignature?.Name);
            Assert.AreEqual(expectedJsonInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            Assert.AreEqual(model.Type, methodSignature?.ReturnType);

            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNull(methodBody);
            var bodyExpression = method?.BodyExpression;
            Assert.IsNotNull(bodyExpression);
            Assert.AreEqual("this.PersistableModelCreateCore(data, options)", bodyExpression!.ToDisplayString());
        }

        // This test validates the persistable model serialization create core method is built correctly
        [TestCase(true)]
        [TestCase(false)]
        public void TestBuildPersistableModelCreateCoreMethod(bool isStruct)
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: isStruct);
            var (model, serialization) = CreateModelAndSerialization(inputModel);

            Assert.IsNotNull(serialization);

            var method = serialization.BuildPersistableModelCreateCoreMethod();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("PersistableModelCreateCore", methodSignature?.Name);
            Assert.IsNull(methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            Assert.AreEqual(model.Type, methodSignature?.ReturnType);

            // Check method modifiers
            MethodSignatureModifiers expectedModifiers;
            if (isStruct)
            {
                expectedModifiers = MethodSignatureModifiers.Private;
            }
            else
            {
                expectedModifiers = MethodSignatureModifiers.Protected;
                if (model.Type.BaseType != null)
                {
                    expectedModifiers |= MethodSignatureModifiers.Override;
                }
                else
                {
                    expectedModifiers |= MethodSignatureModifiers.Virtual;
                }
            }

            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");

            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNotNull(methodBody);
        }

        // This test validates the PersistableModel serialization Create method object declaration is built correctly
        [Test]
        public void BuildPersistableModelCreateMethodObjectDeclaration()
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: true);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelCreateMethodObjectDeclaration();

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Create", methodSignature?.Name);

            var explicitInterface = new CSharpType(typeof(IPersistableModel<object>));
            Assert.AreEqual(explicitInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            Assert.AreEqual(new CSharpType(typeof(object)), methodSignature?.ReturnType);

            // Check method modifiers
            var expectedModifiers = MethodSignatureModifiers.None;
            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");


            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNull(methodBody);
            var bodyExpression = method?.BodyExpression as InvokeMethodExpression;
            Assert.IsNotNull(bodyExpression);
            Assert.AreEqual("Create", bodyExpression?.MethodName);
            Assert.IsNotNull(bodyExpression?.InstanceReference);
            Assert.AreEqual(2, bodyExpression?.Arguments.Count);
        }

        // This test validates the I model deserialization create method is built correctly
        [Test]
        public void TestBuildPersistableModelDeserializationMethod()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelCreateMethod();

            Assert.IsNotNull(method);

            var expectedJsonInterface = new CSharpType(typeof(IPersistableModel<object>), model.Type);
            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("Create", methodSignature?.Name);
            Assert.AreEqual(expectedJsonInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(2, methodSignature?.Parameters.Count);
            var expectedReturnType = expectedJsonInterface.Arguments[0];
            Assert.AreEqual(expectedReturnType, methodSignature?.ReturnType);
        }

        // This test validates the persistable model get format method is built correctly
        [Test]
        public void TestBuildPersistableModelGetFormatMethod()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelGetFormatFromOptionsMethod();

            Assert.IsNotNull(method);

            var expectedJsonInterface = new CSharpType(typeof(IPersistableModel<object>), model.Type);
            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("GetFormatFromOptions", methodSignature?.Name);
            Assert.AreEqual(expectedJsonInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(1, methodSignature?.Parameters.Count);
            var expectedReturnType = new CSharpType(typeof(string));
            Assert.AreEqual(expectedReturnType, methodSignature?.ReturnType);

            var methodBody = method?.BodyExpression;
            Assert.IsNotNull(methodBody);
        }

        // This test validates the persistable model get format method object declaration is built correctly
        [Test]
        public void TestBuildPersistableModelGetFormatMethodObjectDeclaration()
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: true);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var method = serialization.BuildPersistableModelGetFormatFromOptionsObjectDeclaration();

            Assert.IsNotNull(method);

            var expectedInterface = new CSharpType(typeof(IPersistableModel<object>));
            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);
            Assert.AreEqual("GetFormatFromOptions", methodSignature?.Name);
            Assert.AreEqual(expectedInterface, methodSignature?.ExplicitInterface);
            Assert.AreEqual(1, methodSignature?.Parameters.Count);
            var expectedReturnType = new CSharpType(typeof(string));
            Assert.AreEqual(expectedReturnType, methodSignature?.ReturnType);

            // Check method modifiers
            var expectedModifiers = MethodSignatureModifiers.None;
            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers, "Method modifiers do not match the expected value.");


            // Validate body
            var methodBody = method?.BodyStatements;
            Assert.IsNull(methodBody);
            var bodyExpression = method?.BodyExpression as InvokeMethodExpression;
            Assert.IsNotNull(bodyExpression);
            Assert.AreEqual("GetFormatFromOptions", bodyExpression?.MethodName);
            Assert.IsNotNull(bodyExpression?.InstanceReference);
            Assert.AreEqual(1, bodyExpression?.Arguments.Count);
        }

        [Test]
        public void TestBuildFields()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (_, serialization) = CreateModelAndSerialization(inputModel);
            var fields = serialization.Fields;

            Assert.IsNotNull(fields);
            Assert.AreEqual(0, fields.Count);
        }

        [Test]
        public void TestBuildConstructor_ValidateConstructors()
        {
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("requiredString", InputPrimitiveType.String, isRequired: true),
                InputFactory.Property("OptionalInt", InputPrimitiveType.Int32),
                InputFactory.Property("requiredCollection", InputFactory.Array(InputPrimitiveType.String), isRequired: true),
                InputFactory.Property("requiredDictionary", InputFactory.Dictionary(InputPrimitiveType.String), isRequired: true),
             };

            var inputModel = InputFactory.Model("TestModel", properties: properties);

            var (_, serialization) = CreateModelAndSerialization(inputModel);
            var ctors = serialization.Constructors;
            Assert.IsNotNull(ctors);

            Assert.AreEqual(1, ctors.Count);

            var emptyCtor = ctors[0];
            Assert.AreEqual(MethodSignatureModifiers.Internal, emptyCtor.Signature.Modifiers);
            Assert.AreEqual(0, emptyCtor.Signature.Parameters.Count);
        }

        [Test]
        public void TestBuildDeserializationMethod()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);

            var deserializationMethod = serialization.BuildDeserializationMethod();
            Assert.IsNotNull(deserializationMethod);

            var signature = deserializationMethod?.Signature;
            Assert.IsNotNull(signature);
            Assert.AreEqual($"Deserialize{model.Name}", signature?.Name);
            Assert.AreEqual(2, signature?.Parameters.Count);
            Assert.AreEqual(new CSharpType(typeof(JsonElement)), signature?.Parameters[0].Type);
            Assert.AreEqual(new CSharpType(typeof(ModelReaderWriterOptions)), signature?.Parameters[1].Type);
            Assert.AreEqual(model.Type, signature?.ReturnType);
            Assert.AreEqual(MethodSignatureModifiers.Internal | MethodSignatureModifiers.Static, signature?.Modifiers);

            var methodBody = deserializationMethod?.BodyStatements;
            Assert.IsNotNull(methodBody);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SerializedNameIsUsed(bool isRequired)
        {
            var property = InputFactory.Property("mockProperty", new InputNullableType(InputPrimitiveType.Int32), isRequired: isRequired, wireName: "mock_wire_name");
            var inputModel = InputFactory.Model("mockInputModel", properties: [property]);
            var (_, serialization) = CreateModelAndSerialization(inputModel);

            var serializationMethod = serialization.Methods.Single(m => m.Signature.Name == "JsonModelWriteCore");
            var methodBody = serializationMethod.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(isRequired.ToString()), methodBody);
        }

        [Test]
        public void IsExactNamePropertySerializationUsesExactName()
        {
            // When a property has IsExactName, both the C# property identifier and the wire name
            // should appear verbatim in the generated JsonModelWriteCore body — i.e. the wire name
            // is written via WritePropertyName and the C# property reference uses the exact name.
            var property = InputFactory.Property(
                "access_token",
                InputPrimitiveType.String,
                wireName: "access_token",
                isRequired: true,
                isExactName: true);
            var inputModel = InputFactory.Model("mockInputModel", properties: [property]);
            var (model, serialization) = CreateModelAndSerialization(inputModel);

            // C# property name preserves the exact-case name.
            Assert.AreEqual("access_token", model.Properties[0].Name);

            var serializationMethod = serialization.Methods.Single(m => m.Signature.Name == "JsonModelWriteCore");
            var serializationBody = serializationMethod.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile("serialize"), serializationBody);

            var deserializationMethod = serialization.Methods.Single(m => m.Signature.Name.StartsWith("Deserialize"));
            var deserializationBody = deserializationMethod.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile("deserialize"), deserializationBody);
        }

        [Test]
        public void IsExactNameModelSerializationUsesExactName()
        {
            // When a model has IsExactName, the model name is preserved verbatim and
            // generated Deserialize method signature uses the exact name.
            var property = InputFactory.Property("Name", InputPrimitiveType.String, isRequired: true, wireName: "Name");
            var inputModel = InputFactory.Model("snake_case_model", properties: [property], isExactName: true);
            var (model, serialization) = CreateModelAndSerialization(inputModel);

            // C# model name preserves the exact-case name.
            Assert.AreEqual("snake_case_model", model.Name);

            // The deserialization method name is built from the model name verbatim.
            var deserializationMethod = serialization.Methods.Single(m => m.Signature.Name.StartsWith("Deserialize"));
            // cspell:ignore Deserializesnake
            Assert.AreEqual("Deserializesnake_case_model", deserializationMethod.Signature.Name);

            // Full deserialization body uses the exact model name verbatim throughout.
            var deserializationBody = deserializationMethod.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), deserializationBody);
        }

        [Test]
        public void GetUtf8BytesIsUsedForMrwFallback()
        {
            var property = InputFactory.Property(
                "mockProperty",
                InputFactory.Model("SomeExternalModel", external: new InputExternalTypeMetadata("System.IO.File", null, null)));

            var inputModel = InputFactory.Model("mockInputModel", properties: [property]);
            var (_, serialization) = CreateModelAndSerialization(inputModel);

            var deserializationMethod = serialization.Methods.Single(m => m.Signature.Name.StartsWith("Deserialize"));
            using var writer = new CodeWriter();
            writer.WriteMethod(deserializationMethod);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [Test]
        public void ExternalModelPropertiesPreserveReaderOptions()
        {
            // The enclosing options must flow into the ModelReaderWriter.Read fallback for external models
            // so that unknown properties are preserved when reading in the "J" format.
            var externalModel = InputFactory.Model(
                "ExternalModel",
                external: new InputExternalTypeMetadata("System.IO.File", null, null));
            var inputModel = InputFactory.Model("mockInputModel", properties:
            [
                InputFactory.Property("scalar", externalModel),
                InputFactory.Property("list", InputFactory.Array(externalModel)),
                InputFactory.Property("dictionary", InputFactory.Dictionary(externalModel))
            ]);
            var (_, serialization) = CreateModelAndSerialization(inputModel);

            var deserializationMethod = serialization.Methods.Single(m => m.Signature.Name.StartsWith("Deserialize"));
            using var writer = new CodeWriter();
            writer.WriteMethod(deserializationMethod);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [Test]
        public void ReferencedExtensibleEnumUsesInlineConstruction()
        {
            // A property typed as a referenced extensible enum (a value-type struct) must deserialize via
            // inline construction, not the generic ModelReaderWriter.Read<T> fallback (which throws at
            // runtime because the struct has no MRW builder).
            var externalEnum = InputFactory.StringEnum(
                "ExternalKind",
                [("value1", "value1"), ("value2", "value2")],
                isExtensible: true,
                external: new InputExternalTypeMetadata("System.Guid", null, null));
            var property = InputFactory.Property("kind", externalEnum);

            var inputModel = InputFactory.Model("mockInputModel", properties: [property]);
            var (_, serialization) = CreateModelAndSerialization(inputModel);

            var deserializationMethod = serialization.Methods.Single(m => m.Signature.Name.StartsWith("Deserialize"));
            var methodBody = deserializationMethod.BodyStatements!.ToDisplayString();

            Assert.IsFalse(
                methodBody.Contains("ModelReaderWriter.Read<global::System.Guid>"),
                "Referenced extensible enum should not use the ModelReaderWriter.Read<T> fallback.");
            Assert.IsTrue(
                methodBody.Contains("new global::System.Guid("),
                "Referenced extensible enum should be constructed inline from its underlying value.");

            // Serialization must use the enum's underlying value (ToString for a string-backed enum),
            // not a model write.
            var writeBody = serialization.BuildJsonModelWriteCoreMethod().BodyStatements!.ToDisplayString();
            Assert.IsTrue(
                writeBody.Contains("WriteStringValue(") && writeBody.Contains("ToString()"),
                "Referenced extensible enum should serialize via its underlying string value.");
        }

        [Test]
        [NonParallelizable]
        [TestCase("ToolConfig")]
        [TestCase("MyEnumType")]
        [TestCase("MyNonExtensibleEnumType")]
        public async Task LastContractExternalModelUsesMrwFallback(string extType)
        {
            // The last contract references an external model from a NuGet package. The backward compatibility
            // logic must keep treating it as an external type (ModelReaderWriter.Read fallback) instead of
            // calling a non-existent generated Deserialize method on it.
            const string pkgName = "Test.External.Models";
            const string pkgVersion = "1.0.0";
            string tempDir = Path.Combine(Path.GetTempPath(), "TestArtifacts", Guid.NewGuid().ToString());
            string nugetCacheDir = Path.Combine(tempDir, "NuGetCache");
            Directory.CreateDirectory(nugetCacheDir);
            string dllPath = FakeNuGetPackage.Create(
                nugetCacheDir: nugetCacheDir,
                packageName: pkgName,
                version: pkgVersion,
                sourceCode: File.ReadAllText(Helpers.GetAssetFileOrDirectoryPath(true, "External")),
                assemblyVersion: Version.Parse(pkgVersion));
            InputType inputType;
            if (string.Equals(extType, "MyNonExtensibleEnumType"))
            {
                inputType = InputFactory.Enum(
                    extType,
                    underlyingType: InputPrimitiveType.Int32,
                    values: [
                        new InputEnumTypeValue("One", 1, InputPrimitiveType.Int32, summary: default, doc: default),
                        new InputEnumTypeValue("Two", 2, InputPrimitiveType.Int32, summary: default, doc: default),
                        new InputEnumTypeValue("Three", 3, InputPrimitiveType.Int32, summary: default, doc: default)
                    ],
                    external: new InputExternalTypeMetadata($"{pkgName}.{extType}", pkgName, null));
            }
            else
            {
                inputType = InputFactory.Model(
                    extType,
                    external: new InputExternalTypeMetadata($"{pkgName}.{extType}", pkgName, null));
            }
            InputModelType inputModel = InputFactory.Model("A2AToolboxTool", properties:
                [
                    InputFactory.Property("toolConfig", inputType),
                    InputFactory.Property("toolConfigs", InputFactory.Dictionary(inputType))
                ]);
            try
            {
                await MockHelpers.LoadMockGeneratorAsync(
                    inputModels: () => [inputModel],
                    lastContractCompilation: async () =>
                    {
                        // Both the external type resolver and the last contract compilation need the package.
                        ScmCodeModelGenerator.Instance.AddMetadataReference(MetadataReference.CreateFromFile(dllPath));
                        return await Helpers.GetCompilationFromDirectoryAsync(parameters:extType);
                    });

                ModelProvider? model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);
                Assert.IsNotNull(model);
                foreach (var property in model!.Properties)
                {
                    CSharpType externalType = property.Type.IsDictionary ? property.Type.ElementType : property.Type;
                    Assert.IsTrue(externalType.IsFrameworkType, $"{property.Name} should reference the external framework type.");
                }

                MrwSerializationTypeDefinition serialization = model.SerializationProviders.OfType<MrwSerializationTypeDefinition>().Single();
                MethodProvider deserializationMethod = serialization.Methods.Single(m => m.Signature.Name.StartsWith("Deserialize"));
                MethodProvider serializationMethod = serialization.Methods.Single(m => m.Signature.Name.StartsWith("JsonModelWriteCore"));
                using var writer = new CodeWriter();
                StringBuilder sbRoundtrip = new();
                writer.WriteMethod(deserializationMethod);
                sbRoundtrip.Append(writer.ToString(false));
                writer.WriteMethod(serializationMethod);
                sbRoundtrip.Append(writer.ToString(false));
                Assert.AreEqual(Helpers.GetExpectedFromFile(parameters: extType), sbRoundtrip.ToString());

            }
            finally
            {
                ExternalTypeReferenceResolver.Reset();
                Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public async Task LastContractRemovedModelPropertyTypeIsNotUsed()
        {
            // The last contract's ToolboxPolicies.ContentFilterConfiguration property uses the ContentFilterConfiguration
            // model, which has since been renamed to ContentSafetyConfiguration and is no longer generated.
            // Serialization must use the current model rather than the removed one.
            var renamedModel = InputFactory.Model(
                "ContentSafetyConfiguration",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ]);
            var inputModel = InputFactory.Model(
                "ToolboxPolicies",
                properties:
                [
                    InputFactory.Property("contentFilterConfiguration", renamedModel, wireName: "rai_config")
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel, renamedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);
            Assert.IsNotNull(model);
            var serialization = model!.SerializationProviders.OfType<MrwSerializationTypeDefinition>().Single();

            var writeBody = serialization.BuildJsonModelWriteCoreMethod().BodyStatements!.ToDisplayString();
            var readBody = serialization.BuildDeserializationMethod()!.BodyStatements!.ToDisplayString();

            Assert.Multiple(() =>
            {
                Assert.AreEqual(Helpers.GetExpectedFromFile("serialize"), writeBody);
                Assert.AreEqual(Helpers.GetExpectedFromFile("deserialize"), readBody);
            });
        }

        [Test]
        public void TestBuildDeserializationMethodNestedSARD()
        {
            var baseModel = InputFactory.Model("BaseModel");
            var nestedModel = InputFactory.Model("NestedModel", baseModel: baseModel);
            var inputModel = InputFactory.Model("mockInputModel", baseModel: nestedModel);
            var (baseModelProvider, baseSerialization) = CreateModelAndSerialization(baseModel);
            var (nestedModelProvider, nestedSerialization) = CreateModelAndSerialization(nestedModel);
            var (model, serialization) = CreateModelAndSerialization(inputModel);

            Assert.AreEqual(0, model.Fields.Count);
            Assert.AreEqual(0, nestedModelProvider.Fields.Count);
            Assert.AreEqual(1, baseModelProvider.Fields.Count);

            var deserializationMethod = serialization.BuildDeserializationMethod();
            Assert.IsNotNull(deserializationMethod);

            var signature = deserializationMethod?.Signature;
            Assert.IsNotNull(signature);
            Assert.AreEqual($"Deserialize{model.Name}", signature?.Name);
            Assert.AreEqual(2, signature?.Parameters.Count);
            Assert.AreEqual(new CSharpType(typeof(JsonElement)), signature?.Parameters[0].Type);
            Assert.AreEqual(new CSharpType(typeof(ModelReaderWriterOptions)), signature?.Parameters[1].Type);
            Assert.AreEqual(model.Type, signature?.ReturnType);
            Assert.AreEqual(MethodSignatureModifiers.Internal | MethodSignatureModifiers.Static, signature?.Modifiers);

            var methodBody = deserializationMethod?.BodyStatements;
            Assert.IsNotNull(methodBody);
            // validate that only one SARD variable is created.
            var methodBodyString = methodBody!.ToDisplayString();
            var sardDeclaration = "global::System.Collections.Generic.IDictionary<string, global::System.BinaryData> additionalBinaryDataProperties";
            Assert.AreEqual(1, methodBodyString.Split(sardDeclaration).Length - 1);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestBuildImplicitToBinaryContent(bool useStruct)
        {
            var inputModel = InputFactory.Model("mockInputModel", modelAsStruct: useStruct);
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var methods = serialization.Methods;

            Assert.IsTrue(methods.Count > 0);

            var method = methods.FirstOrDefault(m => m.Signature.Name == nameof(BinaryContent));

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);

            var expectedModifiers = MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Implicit | MethodSignatureModifiers.Operator;
            Assert.AreEqual(nameof(BinaryContent), methodSignature?.Name);
            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers);

            var methodParameters = methodSignature?.Parameters;
            Assert.AreEqual(1, methodParameters?.Count);
            Assert.IsTrue(methodSignature?.ReturnType!.Equals(typeof(BinaryContent)));

            var methodBody = method?.BodyStatements;
            Assert.IsNotNull(methodBody);
            Assert.AreEqual(Helpers.GetExpectedFromFile(useStruct.ToString()), methodBody!.ToDisplayString());
        }

        [Test]
        public void TestImplicitToBinaryContentNotGeneratedForNonRootInputModel()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (_, serialization) = CreateModelAndSerialization(inputModel, isRootInput: false);
            var methods = serialization.Methods;

            Assert.IsTrue(methods.Count > 0);

            var method = methods.FirstOrDefault(m => m.Signature.Name == nameof(BinaryContent));

            Assert.IsNull(method);
        }

        [Test]
        public void TestBuildExplicitFromClientResult()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);
            var methods = serialization.Methods;

            Assert.IsTrue(methods.Count > 0);

            var method = methods.FirstOrDefault(m => m.Signature.Name == "MockInputModel");

            Assert.IsNotNull(method);

            var methodSignature = method?.Signature;
            Assert.IsNotNull(methodSignature);

            var expectedModifiers = MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Explicit | MethodSignatureModifiers.Operator;
            Assert.AreEqual(inputModel.Name.ToIdentifierName(), methodSignature?.Name);
            Assert.AreEqual(expectedModifiers, methodSignature?.Modifiers);

            var methodParameters = methodSignature?.Parameters;
            Assert.AreEqual(1, methodParameters?.Count);
            var clientResultParameter = methodParameters?[0];
            Assert.AreEqual(new CSharpType(typeof(ClientResult)), clientResultParameter?.Type);
            Assert.IsTrue(methodSignature?.ReturnType!.Equals(model.Type));

            var methodBody = method?.BodyStatements;
            Assert.IsNotNull(methodBody);
        }

        [Test]
        public void TestExplicitFromClientResultNotGeneratedForNonRootOutputModel()
        {
            var inputModel = InputFactory.Model("mockInputModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel, isRootOutput: false);
            var methods = serialization.Methods;

            Assert.IsTrue(methods.Count > 0);

            var method = methods.FirstOrDefault(m => m.Signature.Name == "MockInputModel");

            Assert.IsNull(method);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestReadOnlyPropertiesHaveWireCheck(bool isRequired)
        {
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("readOnlyInt", InputPrimitiveType.Int32, isRequired: isRequired, isReadOnly: true),
                InputFactory.Property("readOnlyString", InputPrimitiveType.String, isRequired: isRequired, isReadOnly: true),
                InputFactory.Property("readOnlyCollection", InputFactory.Array(InputPrimitiveType.String), isRequired: isRequired, isReadOnly: true),
                InputFactory.Property("readOnlyDictionary", InputFactory.Dictionary(InputPrimitiveType.String), isRequired: isRequired, isReadOnly: true),
            };

            var (_, serialization) = CreateModelAndSerialization(InputFactory.Model("TestModel", properties: properties));
            var method = serialization.BuildJsonModelWriteCoreMethod();
            Assert.IsNotNull(method);
            Assert.IsNotNull(method.BodyStatements);
            bool hasInt = false;
            bool hasString = false;
            bool hasCollection = false;
            bool hasDictionary = false;
            foreach (var statement in method.BodyStatements!)
            {
                if (statement.ToDisplayString().Contains("readOnlyInt"))
                {
                    Assert.IsInstanceOf<IfStatement>(statement);
                    Assert.IsTrue((statement as IfStatement)!.Condition.ToDisplayString()
                        .Contains("options.Format != \"W\""));
                    Assert.AreEqual(!isRequired, statement.ToDisplayString().Contains("IsDefined"));
                    hasInt = true;
                }
                else if (statement.ToDisplayString().Contains("readOnlyString"))
                {
                    Assert.IsInstanceOf<IfStatement>(statement);
                    Assert.IsTrue((statement as IfStatement)!.Condition.ToDisplayString()
                        .Contains("options.Format != \"W\""));
                    Assert.AreEqual(!isRequired, statement.ToDisplayString().Contains("IsDefined"));
                    hasString = true;
                }
                else if (statement.ToDisplayString().Contains("readOnlyCollection"))
                {
                    Assert.IsInstanceOf<IfStatement>(statement);
                    Assert.IsTrue((statement as IfStatement)!.Condition.ToDisplayString()
                        .Contains("options.Format != \"W\""));
                    Assert.AreEqual(!isRequired, statement.ToDisplayString().Contains("IsCollectionDefined"));
                    hasCollection = true;
                }
                else if (statement.ToDisplayString().Contains("readOnlyDictionary"))
                {
                    Assert.IsInstanceOf<IfStatement>(statement);
                    Assert.IsTrue((statement as IfStatement)!.Condition.ToDisplayString()
                        .Contains("options.Format != \"W\""));
                    Assert.AreEqual(!isRequired, statement.ToDisplayString().Contains("IsCollectionDefined"));
                    hasDictionary = true;
                }
            }

            Assert.IsTrue(hasInt);
            Assert.IsTrue(hasString);
            Assert.IsTrue(hasCollection);
            Assert.IsTrue(hasDictionary);
        }

        [Test]
        public void TestIntSerializationStatement(
            [Values(
            InputPrimitiveTypeKind.Integer,
            InputPrimitiveTypeKind.SafeInt,
            InputPrimitiveTypeKind.Int8,
            InputPrimitiveTypeKind.Int16,
            InputPrimitiveTypeKind.Int32,
            InputPrimitiveTypeKind.Int64,
            InputPrimitiveTypeKind.UInt8,
            InputPrimitiveTypeKind.UInt16,
            InputPrimitiveTypeKind.UInt32,
            InputPrimitiveTypeKind.UInt64
            )] InputPrimitiveTypeKind kind,
            [Values("string", null)] string encode)
        {
            var name = kind.ToString().ToLower();
            var properties = new List<InputModelProperty>
            {
                new InputModelProperty("requiredInt", "", "", new InputPrimitiveType(kind, name, $"TypeSpec.{name}", encode), true, false, null, false, "requiredInt", false, false, null, new(json: new("requiredInt"))),
             };

            var inputModel = new InputModelType("TestModel", "TestNamespace", "TestModel", "public", null, "", "Test model.", InputModelTypeUsage.Input, properties, null, Array.Empty<InputModelType>(), null, null, new Dictionary<string, InputModelType>(), null, false, new(), false);

            var (_, serialization) = CreateModelAndSerialization(inputModel);

            Assert.IsTrue(HasMethodBodyStatement(serialization.BuildJsonModelWriteCoreMethod().BodyStatements, encode is null ? "writer.WriteNumberValue(RequiredInt);\n" : "writer.WriteStringValue(RequiredInt.ToString());\n"));
        }

        [TestCase("string")]
        [TestCase(null)]
        public void TestBooleanSerialization(string? encode)
        {
            MockHelpers.LoadMockGenerator();
            var input = new InputPrimitiveType(InputPrimitiveTypeKind.Boolean, "boolean", "TypeSpec.boolean", encode);
            var format = ScmCodeModelGenerator.Instance.TypeFactory.GetSerializationFormat(input);
            var statement = MrwSerializationTypeDefinition.SerializeJsonValueCore(
                typeof(bool),
                new VariableExpression(typeof(bool), "value"),
                new ScopedApi<Utf8JsonWriter>(new VariableExpression(typeof(Utf8JsonWriter), "writer")),
                new ScopedApi<ModelReaderWriterOptions>(new VariableExpression(typeof(ModelReaderWriterOptions), "options")),
                format);

            Assert.AreEqual(Helpers.GetExpectedFromFile(encode ?? "default"), statement.ToDisplayString());
        }

        [TestCase("string")]
        [TestCase(null)]
        public void TestBooleanDeserialization(string? encode)
        {
            MockHelpers.LoadMockGenerator();
            var input = new InputPrimitiveType(InputPrimitiveTypeKind.Boolean, "boolean", "TypeSpec.boolean", encode);
            var format = ScmCodeModelGenerator.Instance.TypeFactory.GetSerializationFormat(input);
            var expression = MrwSerializationTypeDefinition.DeserializeJsonValueCore(
                typeof(bool),
                new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "foo")),
                new ScopedApi<BinaryData>(new VariableExpression(typeof(BinaryData), "data")),
                new ScopedApi<ModelReaderWriterOptions>(new VariableExpression(typeof(ModelReaderWriterOptions), "options")),
                format);

            Assert.AreEqual(Helpers.GetExpectedFromFile(encode ?? "default").TrimEnd(), expression.ToDisplayString());
        }

        [TestCase(typeof(long), SerializationFormat.Int_String, ExpectedResult = "long.Parse(foo.GetString())")]
        [TestCase(typeof(int), SerializationFormat.Int_String, ExpectedResult = "int.Parse(foo.GetString())")]
        [TestCase(typeof(short), SerializationFormat.Int_String, ExpectedResult = "short.Parse(foo.GetString())")]
        [TestCase(typeof(ushort), SerializationFormat.Int_String, ExpectedResult = "ushort.Parse(foo.GetString())")]
        [TestCase(typeof(uint), SerializationFormat.Int_String, ExpectedResult = "uint.Parse(foo.GetString())")]
        [TestCase(typeof(ulong), SerializationFormat.Int_String, ExpectedResult = "ulong.Parse(foo.GetString())")]
        [TestCase(typeof(byte), SerializationFormat.Int_String, ExpectedResult = "byte.Parse(foo.GetString())")]
        [TestCase(typeof(sbyte), SerializationFormat.Int_String, ExpectedResult = "sbyte.Parse(foo.GetString())")]
        [TestCase(typeof(long), SerializationFormat.Default, ExpectedResult = "foo.GetInt64()")]
        [TestCase(typeof(int), SerializationFormat.Default, ExpectedResult = "foo.GetInt32()")]
        [TestCase(typeof(short), SerializationFormat.Default, ExpectedResult = "foo.GetInt16()")]
        [TestCase(typeof(ushort), SerializationFormat.Default, ExpectedResult = "foo.GetUInt16()")]
        [TestCase(typeof(uint), SerializationFormat.Default, ExpectedResult = "foo.GetUInt32()")]
        [TestCase(typeof(ulong), SerializationFormat.Default, ExpectedResult = "foo.GetUInt64()")]
        [TestCase(typeof(byte), SerializationFormat.Default, ExpectedResult = "foo.GetByte()")]
        [TestCase(typeof(sbyte), SerializationFormat.Default, ExpectedResult = "foo.GetSByte()")]
        public string TestIntDeserializeExpression(Type type, SerializationFormat format)
        {
            var expr = MrwSerializationTypeDefinition.DeserializeJsonValueCore(
                type,
                new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "foo")),
                new ScopedApi<BinaryData>(new VariableExpression(typeof(BinaryData), "data")),
                new ScopedApi<ModelReaderWriterOptions>(new VariableExpression(typeof(ModelReaderWriterOptions), "options")),
                format);
            return expr.ToDisplayString();
        }

        [TestCase(SerializationFormat.Duration_Seconds, ExpectedResult = "global::System.TimeSpan.FromSeconds(foo.GetInt32())")]
        [TestCase(SerializationFormat.Duration_Seconds_Int64, ExpectedResult = "global::System.TimeSpan.FromSeconds(foo.GetInt64())")]
        [TestCase(SerializationFormat.Duration_Seconds_Float, ExpectedResult = "global::System.TimeSpan.FromSeconds(foo.GetDouble())")]
        [TestCase(SerializationFormat.Duration_Seconds_Double, ExpectedResult = "global::System.TimeSpan.FromSeconds(foo.GetDouble())")]
        [TestCase(SerializationFormat.Duration_Milliseconds, ExpectedResult = "global::System.TimeSpan.FromMilliseconds(foo.GetInt32())")]
        [TestCase(SerializationFormat.Duration_Milliseconds_Int64, ExpectedResult = "global::System.TimeSpan.FromMilliseconds(foo.GetInt64())")]
        [TestCase(SerializationFormat.Duration_Milliseconds_Float, ExpectedResult = "global::System.TimeSpan.FromMilliseconds(foo.GetDouble())")]
        [TestCase(SerializationFormat.Duration_Milliseconds_Double, ExpectedResult = "global::System.TimeSpan.FromMilliseconds(foo.GetDouble())")]
        [TestCase(SerializationFormat.Duration_ISO8601, ExpectedResult = "foo.GetTimeSpan(\"P\")")]
        [TestCase(SerializationFormat.Duration_Constant, ExpectedResult = "foo.GetTimeSpan(\"c\")")]
        public string TestTimeSpanDeserializeExpression(SerializationFormat format)
        {
            var expr = MrwSerializationTypeDefinition.DeserializeJsonValueCore(
                typeof(TimeSpan),
                new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "foo")),
                new ScopedApi<BinaryData>(new VariableExpression(typeof(BinaryData), "data")),
                new ScopedApi<ModelReaderWriterOptions>(new VariableExpression(typeof(ModelReaderWriterOptions), "options")),
                format);
            return expr.ToDisplayString();
        }

        [TestCase(SerializationFormat.Duration_Seconds, ExpectedResult = "writer.WriteNumberValue(global::System.Convert.ToInt32(global::System.Math.Round(value.TotalSeconds)));\n")]
        [TestCase(SerializationFormat.Duration_Seconds_Int64, ExpectedResult = "writer.WriteNumberValue(global::System.Convert.ToInt64(global::System.Math.Round(value.TotalSeconds)));\n")]
        [TestCase(SerializationFormat.Duration_Seconds_Float, ExpectedResult = "writer.WriteNumberValue(value.TotalSeconds);\n")]
        [TestCase(SerializationFormat.Duration_Seconds_Double, ExpectedResult = "writer.WriteNumberValue(value.TotalSeconds);\n")]
        [TestCase(SerializationFormat.Duration_Milliseconds, ExpectedResult = "writer.WriteNumberValue(global::System.Convert.ToInt32(global::System.Math.Round(value.TotalMilliseconds)));\n")]
        [TestCase(SerializationFormat.Duration_Milliseconds_Int64, ExpectedResult = "writer.WriteNumberValue(global::System.Convert.ToInt64(global::System.Math.Round(value.TotalMilliseconds)));\n")]
        [TestCase(SerializationFormat.Duration_Milliseconds_Float, ExpectedResult = "writer.WriteNumberValue(value.TotalMilliseconds);\n")]
        [TestCase(SerializationFormat.Duration_Milliseconds_Double, ExpectedResult = "writer.WriteNumberValue(value.TotalMilliseconds);\n")]
        [TestCase(SerializationFormat.Duration_ISO8601, ExpectedResult = "writer.WriteStringValue(value, \"P\");\n")]
        [TestCase(SerializationFormat.Duration_Constant, ExpectedResult = "writer.WriteStringValue(value, \"c\");\n")]
        public string TestTimeSpanSerializeStatement(SerializationFormat format)
        {
            var statement = MrwSerializationTypeDefinition.SerializeJsonValueCore(
                typeof(TimeSpan),
                new VariableExpression(typeof(TimeSpan), "value"),
                new ScopedApi<Utf8JsonWriter>(new VariableExpression(typeof(Utf8JsonWriter), "writer")),
                new ScopedApi<ModelReaderWriterOptions>(new VariableExpression(typeof(ModelReaderWriterOptions), "options")),
                format);
            return statement.ToDisplayString();
        }

        [Test]
        public void ModelPropertiesAreNotEvaluatedInConstructor()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model("mockInputModel", properties: [InputFactory.Property("mockProperty", InputPrimitiveType.String, isRequired: true, isReadOnly: true)]);

            // Create a custom model provider that tracks property access
            var trackingModel = new PropertyAccessTrackingModelProvider(inputModel);

            // Create the MrwSerializationTypeDefinition - this should NOT access Properties
            var serialization = new MrwSerializationTypeDefinition(inputModel, trackingModel);

            // Verify that Properties were not accessed during construction
            Assert.IsFalse(trackingModel.PropertiesAccessed, "Model.Properties should not be accessed in the MrwSerializationTypeDefinition constructor");

            // Now access a member that would require Properties (like Methods or Constructors)
            var _ = serialization.Methods;

            // Now Properties should have been accessed
            Assert.IsTrue(trackingModel.PropertiesAccessed, "Model.Properties should be accessed when Methods are requested");
        }

        private class PropertyAccessTrackingModelProvider : ModelProvider
        {
            private readonly InputModelType _inputModel;
            private bool _propertiesAccessed;

            public PropertyAccessTrackingModelProvider(InputModelType inputModel) : base(inputModel)
            {
                _inputModel = inputModel;
            }

            public bool PropertiesAccessed => _propertiesAccessed;

            protected internal override PropertyProvider[] BuildProperties()
            {
                _propertiesAccessed = true;
                return base.BuildProperties();
            }
        }

        /// <summary>
        /// Determines whether the given statement is or contains a statement which is equal to the given code string.
        /// </summary>
        /// <param name="statement"> <c cref="MethodBodyStatement">MethodBodyStatement</c> to check. </param>
        /// <param name="code"> Code string which the expression statement should be transformed to. </param>
        /// <returns> True if there is a <c cref="MethodBodyStatement">MethodBodyStatement</c> matching the given code string. </returns>
        private static bool HasMethodBodyStatement(MethodBodyStatement? statement, string code) => HasMethodBodyStatement(statement, s => s.ToDisplayString() == code);
        private static bool HasMethodBodyStatement(MethodBodyStatement? statement, Func<MethodBodyStatement, bool> predicate) => statement switch
        {
            null => false,
            MethodBodyStatements statements => statements.Statements.Any(s => HasMethodBodyStatement(s, predicate)),
            _ => predicate(statement)
        };

        [Test]
        public void TestGetDeserializationMethodInvocationForType_FrameworkType()
        {
            MockHelpers.LoadMockGenerator();
            // Test that framework types are handled via DeserializeJsonValueCore
            // which uses MRW.Read as a fallback for unsupported types
            var jsonElementVar = new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "element"));
            var dataVar = new VariableExpression(typeof(BinaryData), "data");
            var optionsVar = new VariableExpression(typeof(ModelReaderWriterOptions), "options");

            // String is a framework type that should be handled by DeserializeJsonValueCore
            var frameworkType = new CSharpType(typeof(string));
            var result = MrwSerializationTypeDefinition.GetDeserializationMethodInvocationForType(
                frameworkType,
                jsonElementVar,
                dataVar,
                optionsVar);

            Assert.IsNotNull(result);
            var resultString = result.ToDisplayString();
            // Framework types now go through the type's Deserialize method
            Assert.IsTrue(resultString.Contains("Deserialize"));
        }

        [Test]
        public void TestGetDeserializationMethodInvocationForType_ModelType()
        {
            MockHelpers.LoadMockGenerator();
            // Test that model types use the model's deserialize method
            var inputModel = InputFactory.Model("TestModel");
            var (model, _) = CreateModelAndSerialization(inputModel);

            var jsonElementVar = new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "element"));
            var dataVar = new VariableExpression(typeof(BinaryData), "data");
            var optionsVar = new VariableExpression(typeof(ModelReaderWriterOptions), "options");

            var result = MrwSerializationTypeDefinition.GetDeserializationMethodInvocationForType(
                model.Type,
                jsonElementVar,
                dataVar,
                optionsVar);

            Assert.IsNotNull(result);
            var resultString = result.ToDisplayString();
            // Model types should use the Deserialize extension method
            Assert.IsTrue(resultString.Contains("Deserialize"));
            Assert.IsTrue(resultString.Contains("TestModel"));
        }

        [Test]
        public void TestGetDeserializationMethodInvocationForType_NonModelCSharpType()
        {
            MockHelpers.LoadMockGenerator();
            // Test that non-model CSharpTypes use the type's deserialize method
            var jsonElementVar = new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "element"));
            var dataVar = new VariableExpression(typeof(BinaryData), "data");
            var optionsVar = new VariableExpression(typeof(ModelReaderWriterOptions), "options");

            // Use a type that's not in the type factory
            var customType = new CSharpType(typeof(int));
            var result = MrwSerializationTypeDefinition.GetDeserializationMethodInvocationForType(
                customType,
                jsonElementVar,
                dataVar,
                optionsVar);

            Assert.IsNotNull(result);
            var resultString = result.ToDisplayString();
            // Should call Deserialize on the type
            Assert.IsTrue(resultString.Contains("Deserialize"));
        }

        [Test]
        public void TestGetDeserializationMethodInvocationForType_WithoutOptions()
        {
            MockHelpers.LoadMockGenerator();
            // Test that the method works when options are not provided
            var jsonElementVar = new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "element"));
            var dataVar = new VariableExpression(typeof(BinaryData), "data");

            var frameworkType = new CSharpType(typeof(string));
            var result = MrwSerializationTypeDefinition.GetDeserializationMethodInvocationForType(
                frameworkType,
                jsonElementVar,
                dataVar,
                null);

            Assert.IsNotNull(result);
            var resultString = result.ToDisplayString();
            // Should still deserialize even without options parameter
            Assert.IsTrue(resultString.Contains("Deserialize"));
        }

        [Test]
        public void TestDeserializeJsonValueCore_FrameworkTypeWithMrwFallback()
        {
            MockHelpers.LoadMockGenerator();
            // Test that DeserializeJsonValueCore uses MRW fallback for unsupported framework types
            var jsonElementVar = new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "element"));
            var dataVar = new ScopedApi<BinaryData>(new VariableExpression(typeof(BinaryData), "data"));
            var optionsVar = new ScopedApi<ModelReaderWriterOptions>(new VariableExpression(typeof(ModelReaderWriterOptions), "options"));

            // Use a framework type that's not explicitly handled in DeserializeJsonValueCore
            // This should fall back to ModelReaderWriter.Read
            var unsupportedType = new CSharpType(typeof(System.Reflection.Assembly));
            var result = MrwSerializationTypeDefinition.DeserializeJsonValueCore(
                unsupportedType,
                jsonElementVar,
                dataVar,
                optionsVar,
                SerializationFormat.Default);

            Assert.IsNotNull(result);
            var resultString = result.ToDisplayString();
            // Should use MRW.Read as fallback
            Assert.IsTrue(resultString.Contains("global::System.ClientModel.Primitives.ModelReaderWriter.Read"));
            Assert.IsTrue(resultString.Contains("data"));
        }

        [Test]
        public void TestDeserializeJsonValueCore_SupportedFrameworkTypes()
        {
            MockHelpers.LoadMockGenerator();
            // Test that common framework types are handled correctly without MRW fallback
            var jsonElementVar = new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "element"));
            var dataVar = new ScopedApi<BinaryData>(new VariableExpression(typeof(BinaryData), "data"));
            var optionsVar = new ScopedApi<ModelReaderWriterOptions>(new VariableExpression(typeof(ModelReaderWriterOptions), "options"));

            // Test string
            var stringResult = MrwSerializationTypeDefinition.DeserializeJsonValueCore(
                new CSharpType(typeof(string)),
                jsonElementVar,
                dataVar,
                optionsVar,
                SerializationFormat.Default);
            Assert.IsTrue(stringResult.ToDisplayString().Contains("GetString"));

            // Test int
            var intResult = MrwSerializationTypeDefinition.DeserializeJsonValueCore(
                new CSharpType(typeof(int)),
                jsonElementVar,
                dataVar,
                optionsVar,
                SerializationFormat.Default);
            Assert.IsTrue(intResult.ToDisplayString().Contains("GetInt32"));

            // Test bool
            var boolResult = MrwSerializationTypeDefinition.DeserializeJsonValueCore(
                new CSharpType(typeof(bool)),
                jsonElementVar,
                dataVar,
                optionsVar,
                SerializationFormat.Default);
            Assert.IsTrue(boolResult.ToDisplayString().Contains("GetBoolean"));
        }

        [Test]
        public void TestGetDeserializationMethodInvocationForType_DynamicModel()
        {
            MockHelpers.LoadMockGenerator();
            // Test that dynamic models handle data parameter correctly
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("prop1", InputPrimitiveType.String, isRequired: true)
            };

            var inputModel = InputFactory.Model("DynamicModel", properties: properties, modelAsStruct: false);
            MockHelpers.LoadMockGenerator();

            // Create a model provider
            var modelProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var jsonElementVar = new ScopedApi<JsonElement>(new VariableExpression(typeof(JsonElement), "element"));
            var dataVar = new VariableExpression(typeof(BinaryData), "data");
            var optionsVar = new VariableExpression(typeof(ModelReaderWriterOptions), "options");

            // Call the internal method directly from the test assembly
            var result = MrwSerializationTypeDefinition.GetDeserializationMethodInvocationForType(
                modelProvider!.Type,
                jsonElementVar,
                dataVar,
                optionsVar);

            Assert.IsNotNull(result);
            var resultString = result.ToDisplayString();
            Assert.IsTrue(resultString.Contains("Deserialize"));
        }

        [Test]
        public void TestGetDeserializationMethodInvocationForType_InDeserializationMethod()
        {
            MockHelpers.LoadMockGenerator();
            // Test that GetDeserializationMethodInvocationForType is used correctly in the deserialization method
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("modelProperty", InputFactory.Model("InnerModel"), isRequired: true)
            };

            var innerModel = InputFactory.Model("InnerModel");
            var inputModel = InputFactory.Model("OuterModel", properties: properties);

            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel, innerModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType ? [new MrwSerializationTypeDefinition(modelType, (typeProvider as ModelProvider)!)] : []);

            generator.Object.TypeFactory.RootInputModels.Add(inputModel);
            generator.Object.TypeFactory.RootOutputModels.Add(inputModel);
            generator.Object.TypeFactory.RootInputModels.Add(innerModel);
            generator.Object.TypeFactory.RootOutputModels.Add(innerModel);

            var outerModel = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ModelProvider;
            Assert.IsNotNull(outerModel);

            var serialization = outerModel!.SerializationProviders.FirstOrDefault() as MrwSerializationTypeDefinition;
            Assert.IsNotNull(serialization);

            var deserializationMethod = serialization!.BuildDeserializationMethod();
            Assert.IsNotNull(deserializationMethod);

            var methodBody = deserializationMethod!.BodyStatements!.ToDisplayString();
            // Verify that the deserialization method contains calls to deserialize the inner model
            Assert.IsTrue(methodBody.Contains("InnerModel"));
            Assert.IsTrue(methodBody.Contains("Deserialize"));
        }

        [Test]
        public void TestGetDeserializationMethodInvocationForType_CollectionOfModels()
        {
            MockHelpers.LoadMockGenerator();
            // Test deserialization of collections containing model types
            var innerModel = InputFactory.Model("ItemModel");
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("items", InputFactory.Array(innerModel), isRequired: true)
            };

            var inputModel = InputFactory.Model("CollectionModel", properties: properties);

            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel, innerModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType ? [new MrwSerializationTypeDefinition(modelType, (typeProvider as ModelProvider)!)] : []);

            generator.Object.TypeFactory.RootInputModels.Add(inputModel);
            generator.Object.TypeFactory.RootOutputModels.Add(inputModel);
            generator.Object.TypeFactory.RootInputModels.Add(innerModel);
            generator.Object.TypeFactory.RootOutputModels.Add(innerModel);

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ModelProvider;
            Assert.IsNotNull(model);

            var serialization = model!.SerializationProviders.FirstOrDefault() as MrwSerializationTypeDefinition;
            Assert.IsNotNull(serialization);

            var deserializationMethod = serialization!.BuildDeserializationMethod();
            Assert.IsNotNull(deserializationMethod);

            var methodBody = deserializationMethod!.BodyStatements!.ToDisplayString();
            // Verify that array deserialization includes item model deserialization
            Assert.IsTrue(methodBody.Contains("ItemModel"));
        }

        [Test]
        public void TestGetDeserializationMethodInvocationForType_DictionaryOfModels()
        {
            MockHelpers.LoadMockGenerator();
            // Test deserialization of dictionaries with model values
            var valueModel = InputFactory.Model("ValueModel");
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("values", InputFactory.Dictionary(valueModel), isRequired: true)
            };

            var inputModel = InputFactory.Model("DictionaryModel", properties: properties);

            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel, valueModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType ? [new MrwSerializationTypeDefinition(modelType, (typeProvider as ModelProvider)!)] : []);

            generator.Object.TypeFactory.RootInputModels.Add(inputModel);
            generator.Object.TypeFactory.RootOutputModels.Add(inputModel);
            generator.Object.TypeFactory.RootInputModels.Add(valueModel);
            generator.Object.TypeFactory.RootOutputModels.Add(valueModel);

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ModelProvider;
            Assert.IsNotNull(model);

            var serialization = model!.SerializationProviders.FirstOrDefault() as MrwSerializationTypeDefinition;
            Assert.IsNotNull(serialization);

            var deserializationMethod = serialization!.BuildDeserializationMethod();
            Assert.IsNotNull(deserializationMethod);

            var methodBody = deserializationMethod!.BodyStatements!.ToDisplayString();
            // Verify that dictionary deserialization includes value model deserialization
            Assert.IsTrue(methodBody.Contains("ValueModel"));
        }

        [Test]
        public void TestSerializationTypeNameMatchesModelProviderName()
        {
            // This test validates that MrwSerializationTypeDefinition.BuildName() uses _model.Name
            // Create a simple model
            var inputModel = InputFactory.Model("testModel");
            var (model, serialization) = CreateModelAndSerialization(inputModel);

            // The serialization type name should match the model provider name
            Assert.AreEqual(model.Name, serialization.Name,
                "Serialization type name should match ModelProvider name");

            // The deserialization method should also use the model provider name
            var deserializationMethod = serialization.BuildDeserializationMethod();
            Assert.IsNotNull(deserializationMethod);
            Assert.AreEqual($"Deserialize{model.Name}", deserializationMethod.Signature.Name,
                "Deserialization method name should use ModelProvider name");
        }

        [TestCase("commaDelimited", ",")]
        [TestCase("spaceDelimited", " ")]
        [TestCase("pipeDelimited", "|")]
        [TestCase("newlineDelimited", "\\n")]
        public void TestArrayEncodingSerializationStatement(string encoding, string expectedDelimiter)
        {
            Enum.TryParse<ArrayKnownEncoding>(encoding, ignoreCase: true, out var arrayEncoding);
            var arrayType = new InputArrayType("TestArray", "TypeSpec.Array", InputPrimitiveType.String);
            var arrayProperty = new InputModelProperty(
                "TestArray",
                "Test array property summary",
                "Test array property",
                arrayType,
                true,
                false,
                null,
                false,
                "testArray",
                false,
                false,
                null,
                new(json: new("testArray")),
                arrayEncoding);

            var properties = new List<InputModelProperty> { arrayProperty };
            var inputModel = new InputModelType("TestModel", "TestNamespace", "TestModel", "public", null, null, "Test model.", InputModelTypeUsage.Input, properties, null, Array.Empty<InputModelType>(), null, null, new Dictionary<string, InputModelType>(), null, false, new(), false);

            var (_, serialization) = CreateModelAndSerialization(inputModel);
            var writeMethod = serialization.BuildJsonModelWriteCoreMethod();
            var methodBody = writeMethod.BodyStatements!.ToDisplayString();

            Assert.IsTrue(methodBody.Contains($"string.Join(\"{expectedDelimiter}\", TestArray)"),
                $"Expected serialization to use string.Join with delimiter '{expectedDelimiter}', but got: {methodBody}");
        }

        [TestCase("commaDelimited", ",")]
        [TestCase("spaceDelimited", " ")]
        [TestCase("pipeDelimited", "|")]
        [TestCase("newlineDelimited", "\\n")]
        public void TestArrayEncodingDeserializationStatement(string encoding, string expectedDelimiter)
        {
            Enum.TryParse<ArrayKnownEncoding>(encoding, ignoreCase: true, out var arrayEncoding);
            var arrayType = new InputArrayType("TestArray", "TypeSpec.Array", InputPrimitiveType.String);
            var arrayProperty = new InputModelProperty(
                "TestArray",
                "Test array property summary",
                "Test array property",
                arrayType,
                true,
                false,
                null,
                false,
                "testArray",
                false,
                false,
                null,
                new(json: new("testArray")),
                arrayEncoding);

            var properties = new List<InputModelProperty> { arrayProperty };
            var inputModel = new InputModelType("TestModel", "TestNamespace", "TestModel", "public", null, null, "Test model.", InputModelTypeUsage.Input, properties, null, Array.Empty<InputModelType>(), null, null, new Dictionary<string, InputModelType>(), null, false, new(), false);

            var (_, serialization) = CreateModelAndSerialization(inputModel);
            var deserializeMethod = serialization.BuildDeserializationMethod();
            var methodBody = deserializeMethod.BodyStatements!.ToDisplayString();

            Assert.IsTrue(methodBody.Contains($".Split('{expectedDelimiter}')") || methodBody.Contains($".Split(\"{expectedDelimiter}\")"),
                $"Expected deserialization to use Split with delimiter '{expectedDelimiter}', but got: {methodBody}");
        }

        [Test]
        public void TestBuildToBinaryContentMethod_DualFormatModel_MethodGenerated()
        {
            // Create a model that supports both JSON and XML
            var inputModel = InputFactory.Model("DualFormatModel", usage: InputModelTypeUsage.Json | InputModelTypeUsage.Xml);
            var (model, serialization) = CreateModelAndSerialization(inputModel, clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            // Verify the ToBinaryContent method is generated
            var toBinaryContentMethod = serialization.Methods.FirstOrDefault(m =>
                m.Signature.Name == "ToBinaryContent" &&
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));

            Assert.IsNotNull(toBinaryContentMethod, "ToBinaryContent method should be generated for dual-format models");
            Assert.AreEqual(1, toBinaryContentMethod!.Signature.Parameters.Count);
            Assert.AreEqual("format", toBinaryContentMethod.Signature.Parameters[0].Name);
            Assert.AreEqual(typeof(string), toBinaryContentMethod.Signature.Parameters[0].Type.FrameworkType);
        }

        [Test]
        public void TestBuildToBinaryContentMethod_JsonOnlyModel_MethodNotGenerated()
        {
            // Create a model that supports only JSON
            var inputModel = InputFactory.Model("JsonOnlyModel", usage: InputModelTypeUsage.Json);
            var (model, serialization) = CreateModelAndSerialization(inputModel, clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            // Verify the ToBinaryContent method is NOT generated
            var toBinaryContentMethod = serialization.Methods.FirstOrDefault(m =>
                m.Signature.Name == "ToBinaryContent" &&
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));

            Assert.IsNull(toBinaryContentMethod, "ToBinaryContent method should not be generated for JSON-only models");
            Assert.IsFalse(serialization.Methods.Any(m => m.Signature.Name == "FromClientResult"),
                "FromClientResult should not be generated when the client options don't carry model proxies");
        }

        [Test]
        public void TestBuildToBinaryContentMethod_XmlOnlyModel_MethodNotGenerated()
        {
            // Create a model that supports only XML
            var inputModel = InputFactory.Model("XmlOnlyModel", usage: InputModelTypeUsage.Xml);
            var (model, serialization) = CreateModelAndSerialization(inputModel, clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            // Verify the ToBinaryContent method is NOT generated
            var toBinaryContentMethod = serialization.Methods.FirstOrDefault(m =>
                m.Signature.Name == "ToBinaryContent" &&
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));

            Assert.IsNull(toBinaryContentMethod, "ToBinaryContent method should not be generated for XML-only models");
        }

        // Clients convert request bodies and responses with the options built from their configured model proxies,
        // which the cast operators can't take.
        [TestCase(InputModelTypeUsage.Json)]
        [TestCase(InputModelTypeUsage.Xml)]
        [TestCase(InputModelTypeUsage.Json | InputModelTypeUsage.Xml)]
        public void ModelProxyConversionsTakeClientOptions(InputModelTypeUsage usage)
        {
            var inputModel = InputFactory.Model("TestModel", usage: usage);
            var (_, serialization) = CreateModelAndSerialization(inputModel);

            var conversions = serialization.Methods
                .Where(m => m.Signature.Name is "ToBinaryContent" or "FromClientResult")
                .ToArray();
            Assert.AreEqual(2, conversions.Length);
            Assert.IsTrue(conversions.All(m => m.Signature.Parameters[^1].Type.Equals(typeof(ModelReaderWriterOptions))));

            using var writer = new CodeWriter();
            foreach (var conversion in conversions)
            {
                writer.WriteMethod(conversion);
            }
            Assert.AreEqual(Helpers.GetExpectedFromFile(usage.ToString().Replace(", ", ",")), writer.ToString(false));
        }

        // ToBinaryContent is virtual and derived models override it. FromClientResult is static, so derived models hide it
        // with "new".
        [Test]
        public void DerivedModelProxyConversionsOverrideOrHideBaseConversions()
        {
            var baseModel = InputFactory.Model("BaseModel");
            var derivedModel = InputFactory.Model("DerivedModel", baseModel: baseModel);
            var leafModel = InputFactory.Model("LeafModel", baseModel: derivedModel);
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [baseModel, derivedModel, leafModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType && typeProvider is ModelProvider modelProvider ? [new MrwSerializationTypeDefinition(modelType, modelProvider)] : []);
            generator.Object.TypeFactory.RootInputModels.UnionWith([baseModel, derivedModel, leafModel]);
            generator.Object.TypeFactory.RootOutputModels.UnionWith([baseModel, derivedModel, leafModel]);

            Assert.AreEqual(MethodSignatureModifiers.Internal | MethodSignatureModifiers.Virtual, GetConversion(baseModel, "ToBinaryContent")?.Modifiers);
            Assert.AreEqual(MethodSignatureModifiers.Internal | MethodSignatureModifiers.Override, GetConversion(derivedModel, "ToBinaryContent")?.Modifiers);
            Assert.AreEqual(MethodSignatureModifiers.Internal | MethodSignatureModifiers.Override, GetConversion(leafModel, "ToBinaryContent")?.Modifiers);
            Assert.AreEqual(MethodSignatureModifiers.Internal | MethodSignatureModifiers.Static, GetConversion(baseModel, "FromClientResult")?.Modifiers);
            Assert.AreEqual(MethodSignatureModifiers.Internal | MethodSignatureModifiers.Static | MethodSignatureModifiers.New, GetConversion(derivedModel, "FromClientResult")?.Modifiers);

            static MethodSignature? GetConversion(InputModelType model, string name)
                => ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(model)?.SerializationProviders
                    .OfType<MrwSerializationTypeDefinition>().Single().Methods
                    .SingleOrDefault(m => m.Signature.Name == name)?.Signature;
        }

        // Structs can't declare virtual members, so their ToBinaryContent isn't virtual.
        [Test]
        public void ProxyConversionIsNotVirtualForStructModels()
        {
            var structModel = InputFactory.Model("StructModel", modelAsStruct: true);
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [structModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType && typeProvider is ModelProvider modelProvider ? [new MrwSerializationTypeDefinition(modelType, modelProvider)] : []);
            generator.Object.TypeFactory.RootInputModels.Add(structModel);

            var conversion = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(structModel)?.SerializationProviders
                .OfType<MrwSerializationTypeDefinition>().Single().Methods
                .SingleOrDefault(m => m.Signature.Name == "ToBinaryContent");
            Assert.AreEqual(MethodSignatureModifiers.Internal, conversion?.Signature.Modifiers);
        }

        // Models that support JSON and XML pick the format from the Content-Type header. A response API that can't provide
        // the header value gets one warning for the model instead of failing generation, and both conversions read XML.
        [Test]
        public void ResponseConversionsReportMissingContentTypeHeaderValue()
        {
            var inputModel = InputFactory.Model(
                "TestModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json | InputModelTypeUsage.Xml);
            using var output = new MemoryStream();
            using var emitter = new Emitter(output);
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType && typeProvider is ModelProvider modelProvider ? [new MrwSerializationTypeDefinition(modelType, modelProvider)] : [],
                httpResponseApi: ResponseWithoutHeaderValues.Instance);
            generator.SetupGet(p => p.Emitter).Returns(emitter);
            generator.Object.TypeFactory.RootOutputModels.Add(inputModel);

            var conversions = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)?.SerializationProviders
                .OfType<MrwSerializationTypeDefinition>().Single().Methods
                .Where(m => m.Signature.Name is "FromClientResult" or "TestModel")
                .Select(m => m.BodyStatements?.ToDisplayString())
                .ToArray();

            Assert.AreEqual(2, conversions?.Length);
            foreach (var body in conversions ?? [])
            {
                StringAssert.DoesNotContain("Content-Type", body);
                StringAssert.Contains("global::System.Xml.Linq.XElement.Load", body);
            }
            output.Position = 0;
            using var reader = new StreamReader(output, Encoding.UTF8);
            var diagnostics = reader.ReadToEnd();
            Assert.AreEqual(1, Regex.Matches(diagnostics, @"""code"":""content-type-header-unavailable""").Count);
            StringAssert.Contains(@"""severity"":""warning""", diagnostics);
            StringAssert.Contains("TestModel reads responses as XML", diagnostics);
        }

        private record ResponseWithoutHeaderValues : PipelineResponseProvider
        {
            private static HttpResponseApi? _instance;
            internal static new HttpResponseApi Instance => _instance ??= new ResponseWithoutHeaderValues(ValueExpression.Empty);

            public ResponseWithoutHeaderValues(ValueExpression original) : base(original)
            {
            }

            public override ScopedApi<bool> TryGetHeader(string name, out ScopedApi<string>? value)
            {
                var result = base.TryGetHeader(name, out _);
                value = null;
                return result;
            }

            public override HttpResponseApi FromExpression(ValueExpression original) => new ResponseWithoutHeaderValues(original);

            public override HttpResponseApi ToExpression() => this;
        }

        [Test]
        public void TestDeserializationOfByteArrayPropertyUsesGetBytesFromBase64()
        {
            var inputModel = InputFactory.Model("TestModel", properties:
                [InputFactory.Property("data", InputPrimitiveType.Base64)]);

            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType ? [new MrwSerializationTypeDefinition(modelType, (typeProvider as ModelProvider)!)] : [],
                createCSharpTypeCore: (inputType) => inputType is InputPrimitiveType { Kind: InputPrimitiveTypeKind.Bytes }
                    ? new CSharpType(typeof(byte[]))
                    : null!,
                createCSharpTypeCoreFallback: (inputType) => inputType is InputPrimitiveType { Kind: InputPrimitiveTypeKind.Bytes });

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ModelProvider;
            var serialization = model!.SerializationProviders.FirstOrDefault() as MrwSerializationTypeDefinition;
            Assert.IsNotNull(serialization);

            var deserializationMethod = serialization!.BuildDeserializationMethod();
            var methodBody = deserializationMethod!.BodyStatements!.ToDisplayString();

            Assert.IsTrue(methodBody.Contains("GetBytesFromBase64(\"D\")"),
                $"byte[] property with Base64 format should use GetBytesFromBase64(\"D\"). Actual:\n{methodBody}");
            Assert.IsFalse(methodBody.Contains("EnumerateArray"),
                $"byte[] property should not use array enumeration. Actual:\n{methodBody}");
        }

        [Test]
        public void TestDeserializationOfBase64UrlByteArrayPropertyUsesGetBytesFromBase64()
        {
            var inputModel = InputFactory.Model("TestModel", properties:
                [InputFactory.Property("data", InputPrimitiveType.Base64Url)]);

            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType ? [new MrwSerializationTypeDefinition(modelType, (typeProvider as ModelProvider)!)] : [],
                createCSharpTypeCore: (inputType) => inputType is InputPrimitiveType { Kind: InputPrimitiveTypeKind.Bytes }
                    ? new CSharpType(typeof(byte[]))
                    : null!,
                createCSharpTypeCoreFallback: (inputType) => inputType is InputPrimitiveType { Kind: InputPrimitiveTypeKind.Bytes });

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ModelProvider;
            var serialization = model!.SerializationProviders.FirstOrDefault() as MrwSerializationTypeDefinition;
            Assert.IsNotNull(serialization);

            var deserializationMethod = serialization!.BuildDeserializationMethod();
            var methodBody = deserializationMethod!.BodyStatements!.ToDisplayString();

            Assert.IsTrue(methodBody.Contains("GetBytesFromBase64(\"U\")"),
                $"byte[] property with Base64Url format should use GetBytesFromBase64(\"U\"). Actual:\n{methodBody}");
            Assert.IsFalse(methodBody.Contains("EnumerateArray"),
                $"byte[] property should not use array enumeration. Actual:\n{methodBody}");
        }

        [TestCase(false, "D")]
        [TestCase(true, "U")]
        public void TestSerializationOfBinaryDataPropertyAvoidsCopy(bool useBase64Url, string format)
        {
            var inputModel = InputFactory.Model("TestModel", properties:
                [InputFactory.Property("data", useBase64Url ? InputPrimitiveType.Base64Url : InputPrimitiveType.Base64)]);
            var (_, serialization) = CreateModelAndSerialization(inputModel);

            var methodBody = serialization.BuildJsonModelWriteCoreMethod().BodyStatements!.ToDisplayString();

            Assert.AreEqual(Helpers.GetExpectedFromFile(format), methodBody);
        }

        [TestCase(typeof(BinaryData))]
        [TestCase(typeof(byte[]))]
        [TestCase(typeof(System.IO.Stream))]
        public void TestDeserializationOfNonBase64PropertyUsesGetUtf8Bytes(Type propertyType)
        {
            var bytesNoEncoding = new InputPrimitiveType(InputPrimitiveTypeKind.Bytes, "bytes", "TypeSpec.bytes");
            var inputModel = InputFactory.Model("TestModel", properties:
                [InputFactory.Property("data", bytesNoEncoding)]);

            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [inputModel],
                createSerializationsCore: (inputType, typeProvider) =>
                    inputType is InputModelType modelType ? [new MrwSerializationTypeDefinition(modelType, (typeProvider as ModelProvider)!)] : [],
                createCSharpTypeCore: (inputType) => inputType is InputPrimitiveType { Kind: InputPrimitiveTypeKind.Bytes }
                    ? new CSharpType(propertyType)
                    : null!,
                createCSharpTypeCoreFallback: (inputType) => inputType is InputPrimitiveType { Kind: InputPrimitiveTypeKind.Bytes });

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ModelProvider;
            var serialization = model!.SerializationProviders.FirstOrDefault() as MrwSerializationTypeDefinition;
            Assert.IsNotNull(serialization);

            var deserializationMethod = serialization!.BuildDeserializationMethod();
            var methodBody = deserializationMethod!.BodyStatements!.ToDisplayString();

            Assert.IsTrue(methodBody.Contains("GetUtf8Bytes"),
                $"Property with no encoding should use GetUtf8Bytes(). Actual:\n{methodBody}");
            Assert.IsFalse(methodBody.Contains("GetRawText"),
                $"Property with no encoding should not transcode raw JSON. Actual:\n{methodBody}");
            if (propertyType == typeof(byte[]))
            {
                Assert.IsTrue(methodBody.Contains("ToArray"),
                    $"byte[] property with no encoding should call ToArray(). Actual:\n{methodBody}");
            }
            else if (propertyType == typeof(System.IO.Stream))
            {
                Assert.IsTrue(methodBody.Contains("ToStream"),
                    $"Stream property with no encoding should call ToStream(). Actual:\n{methodBody}");
            }
            Assert.IsFalse(methodBody.Contains("EnumerateArray"),
                $"byte[] property should not use array enumeration. Actual:\n{methodBody}");
        }

    }
}
