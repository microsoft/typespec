// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.EnumProvider
{
    public class EnumProviderSerializationTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            MockHelpers.LoadMockGenerator();
        }

        [Test]
        public void AcronymCorrectionsReserveEnumSerializationHelpers([Values(false, true)] bool modelCollision,
            [Values(false, true)] bool reverseOrder, [Values(false, true)] bool sameNamespace)
        {
            var first = InputFactory.StringEnum("ECDHKey", [("First", "first")]);
            var otherNamespace = sameNamespace ? "Sample.Models" : "Other.Models";
            var second = InputFactory.StringEnum("ECDiffieHellmanKeyExtensions", [("Second", "second")], clientNamespace: otherNamespace);
            var model = InputFactory.Model("ECDiffieHellmanKeyExtensions", @namespace: otherNamespace);
            MockHelpers.LoadMockGenerator(
                inputEnums: () => modelCollision ? [first] : reverseOrder ? [second, first] : [first, second],
                inputModels: () => modelCollision ? [model] : []);
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var provider = factory.CreateEnum(first)!;
            var helper = provider.SerializationProviders.Single();
            TypeProvider collision = modelCollision ? factory.CreateModel(model)! : factory.CreateEnum(second)!;

            Assert.AreEqual(sameNamespace ? "ECDHKey" : "ECDiffieHellmanKey", provider.Name);
            Assert.AreNotEqual(helper.Type, collision.Type);
            Assert.IsNotEmpty(new TypeProviderWriter(helper).Write().Content);
            Assert.IsNotEmpty(new TypeProviderWriter(collision).Write().Content);
        }

        [Test]
        public void ModelCorrectionCannotClaimExistingEnumHelper()
        {
            var inputEnum = InputFactory.StringEnum("ECDiffieHellmanKey", [("First", "first")]);
            var inputModel = InputFactory.Model("ECDHKeyExtensions");
            MockHelpers.LoadMockGenerator(inputEnums: () => [inputEnum], inputModels: () => [inputModel]);
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var helper = factory.CreateEnum(inputEnum)!.SerializationProviders.Single();

            Assert.AreEqual("ECDHKeyExtensions", model.Name);
            Assert.AreNotEqual(helper.Type, model.Type);
        }

        private static object[] ValidateTypes(bool isExtensible)
        {
            var intType = InputFactory.Int32Enum(
                "mockInputEnum",
                [("One", 1), ("Two", 2)],
                isExtensible: isExtensible);

            var floatType = InputFactory.Float32Enum(
                "mockInputEnum",
                [("One", 1f), ("Two", 2f)],
                isExtensible: isExtensible);

            var stringType = InputFactory.StringEnum(
                "mockInputEnum",
                [("One", "1"), ("Two", "2")],
                isExtensible: isExtensible);

            return [intType, floatType, stringType];
        }

        [TestCaseSource(nameof(ValidateTypes), [false])]
        public void ValidateToEnumMethodsFixed(InputEnumType inputEnum)
        {
            TypeProvider? enumType = ScmCodeModelGenerator.Instance.TypeFactory.CreateEnum(inputEnum);
            Assert.NotNull(enumType);
            var serialization = enumType!.SerializationProviders.FirstOrDefault();
            Assert.IsNotNull(serialization);
            MethodProvider? method = serialization!.Methods.Where(m => m.Signature.Name.Contains("Enum")).FirstOrDefault();
            // Cast method.BodyExpression to SwitchCaseExpression
            if (method!.BodyStatements is MethodBodyStatements methodBodyStatements)
            {
                // Verify that there are the correct number of cases (values + 1 for throw)
                Assert.AreEqual(inputEnum.Values.Count + 1, methodBodyStatements.Statements.Count());
            }
        }

        [TestCaseSource(nameof(ValidateTypes), [false])]
        public void ValidateToSerialMethodsFixed(InputEnumType inputEnum)
        {
            TypeProvider? enumType = ScmCodeModelGenerator.Instance.TypeFactory.CreateEnum(inputEnum);
            Assert.NotNull(enumType);
            var serialization = enumType!.SerializationProviders.FirstOrDefault();
            Assert.IsNotNull(serialization);
            MethodProvider? method = serialization!.Methods.Where(m => m.Signature.Name.Contains("ToSerial")).FirstOrDefault();
            if (inputEnum.ValueType == InputPrimitiveType.Int32)
            {
                Assert.IsNull(method);
            }
            else
            {
                // Cast method.BodyExpression to SwitchCaseExpression
                if (method!.BodyExpression is SwitchExpression switchExpression)
                {
                    // Verify that the switch case expression has the correct number of cases (values + 1 for throw)
                    Assert.AreEqual(inputEnum.Values.Count + 1, switchExpression.Cases.Count());

                    // Third case should be a throw
                    var caseExpression = switchExpression.Cases[2].Expression as KeywordExpression;
                    Assert.IsNotNull(caseExpression);
                    Assert.AreEqual("throw", caseExpression!.Keyword);
                    Assert.IsTrue(caseExpression!.Expression!.ToString().Contains("ArgumentOutOfRangeException"));
                }
            }
        }

        [TestCaseSource(nameof(ValidateTypes), [true])]
        public void ValidateToEnumMethodsExtensible(InputEnumType inputEnum)
        {
            TypeProvider? enumType = ScmCodeModelGenerator.Instance.TypeFactory.CreateEnum(inputEnum);
            Assert.NotNull(enumType);
            var serialization = enumType!.SerializationProviders.FirstOrDefault();

            // if inputEnum.ValueType is string, there should be no serialization provider
            if (inputEnum.ValueType == InputPrimitiveType.String)
            {
                Assert.IsNull(serialization);
            }
            else
            {
                // if inputEnum.ValueType is not string, there should be no Enum serialization method
                MethodProvider? method = serialization!.Methods.Where(m => m.Signature.Name.Contains("Enum")).FirstOrDefault();
                Assert.IsNull(method);
            }
        }

        // Regression test for the "Not an enum type" crash, guarding the original crash site.
        //
        // An enum mapped to an existing external type (via @alternateType, surfaced as
        // InputType.External) must be skipped during library generation rather than emitted.
        // Otherwise building the OutputLibrary reaches EnsureBuilt -> BuildSerializationProviders ->
        // ScmTypeFactory.CreateExtensibleEnumSerializations, which calls CSharpType.UnderlyingEnumType
        // on the resolved external (non-enum) type and throws InvalidOperationException("Not an enum type").
        // System.Uri stands in for an external extensible-enum struct such as OpenAI's ResponseToolKind.
        [Test]
        public void ExternalExtensibleEnum_NotEmittedFromOutputLibrary()
        {
            var externalEnum = InputFactory.StringEnum(
                "ExternalToolType",
                [("value1", "value1"), ("value2", "value2")],
                isExtensible: true,
                external: new InputExternalTypeMetadata("System.Uri", null, null));

            MockHelpers.LoadMockGenerator(inputEnums: () => [externalEnum]);

            // Building the library must not throw, and the external enum must not be generated.
            var providers = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders;
            Assert.IsEmpty(providers.OfType<Generator.Providers.EnumProvider>().Where(e => e.Name == "ExternalToolType"));
        }

        [TestCaseSource(nameof(ValidateTypes), [true])]
        public void ValidateToSerialMethodsExtensible(InputEnumType inputEnum)
        {
            TypeProvider? enumType = ScmCodeModelGenerator.Instance.TypeFactory.CreateEnum(inputEnum);
            Assert.NotNull(enumType);
            TypeProvider? serialization = enumType!.SerializationProviders.FirstOrDefault();

            // if inputEnum.ValueType is string, there should be no serialization provider
            if (inputEnum.ValueType == InputPrimitiveType.String)
            {
                Assert.IsNull(serialization);
            }
            else
            {
                Assert.IsNotNull(serialization);
                MethodProvider? method = serialization!.Methods.Where(m => m.Signature.Name.Contains("ToSerial")).FirstOrDefault();
                // Cast method.BodyExpression to MemberExpression
                if (method!.BodyExpression is MemberExpression memberExpression)
                {
                    Assert.AreEqual("_value", memberExpression.MemberName);
                }
            }
        }
    }
}
