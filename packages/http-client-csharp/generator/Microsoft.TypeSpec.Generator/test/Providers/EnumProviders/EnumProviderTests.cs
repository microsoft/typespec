// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore DBOSIP IPDBOS IPECDH IPHTTP IOIP readded Ecdiffie

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Microsoft.TypeSpec.Generator.Utilities;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Providers
{
    public class EnumProviderTests
    {
        internal const string NewLine = "\n";

        [Test]
        public async Task BackCompatibilityIgnoresExperimentalEnum(
            [Values("Fixed", "Extensible")] string shape,
            [Values] bool previouslyExperimental,
            [Values] bool currentlyExperimental)
        {
            await MockHelpers.LoadMockGeneratorAsync(lastContractCompilation: async () =>
            {
                var compilation = await Helpers.GetCompilationFromDirectoryAsync(shape);
                if (previouslyExperimental)
                {
                    return compilation;
                }
                var tree = compilation.SyntaxTrees.Single(t => t.FilePath.EndsWith("Choice.cs", StringComparison.Ordinal));
                var root = tree.GetRoot();
                var updatedRoot = root.ReplaceNodes(root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>(),
                    (_, declaration) => declaration.WithAttributeLists(default));
                return compilation.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(updatedRoot, tree.Options));
            });
            var input = InputFactory.Int32Enum("Choice", [("Preview", 10)], isExtensible: shape == "Extensible");
            if (currentlyExperimental)
            {
                InputFactory.Experimental(input, "CURRENT001");
            }
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.ProcessTypeForBackCompatibility();

            Assert.AreEqual(previouslyExperimental ? 1 : 2, provider.EnumValues.Count);
            Assert.AreEqual(previouslyExperimental || shape == "Extensible" ? 10 : 42,
                provider.EnumValues.Single(v => v.Name == "Preview").Value);
        }

        [Test]
        public async Task ExperimentalFixedEnumDependenciesSurviveBackCompatibility(
            [Values] bool numeric,
            [Values("none", "dependencies", "public")] string metadata)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var input = numeric
                ? InputFactory.Int32Enum("Choice", [("Preview", 10), ("Stable", 20)])
                : InputFactory.StringEnum("Choice", [("Preview", "preview"), ("Stable", "stable")], isExtensible: false);
            if (metadata != "none")
            {
                InputFactory.Experimental(input.Values[0], metadata == "public" ? "MEMBER001" : null, "DEP001", "DEP001", "DEP002");
            }
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            var original = provider.EnumValues.Single(member => member.Name == "Preview");
            var visitorSuppression = new SuppressionStatement(null, Snippet.Literal("VISITOR001"), "Visitor dependency.");
            original.Field.Update(suppressions: [.. original.Field.Suppressions, visitorSuppression]);
            provider.ProcessTypeForBackCompatibility();
            var preview = provider.EnumValues.Single(member => member.Name == "Preview");
            var expectedDependencies = metadata == "none" ? ["VISITOR001"] : new[] { "DEP001", "DEP002", "VISITOR001" };

            Assert.AreNotSame(original.Field, preview.Field);
            Assert.AreSame(input.Values[0].Experimental, preview.Experimental);
            CollectionAssert.AreEqual(expectedDependencies.Select(id => Snippet.Literal(id).ToDisplayString()),
                preview.Field.Suppressions.Select(suppression => suppression.Code.ToDisplayString()));
            Assert.AreSame(visitorSuppression, preview.Field.Suppressions.Last());
            Assert.AreEqual(metadata == "public" ? 1 : 0, preview.Field.Attributes.Count);
            Assert.AreEqual(numeric ? 42 : "preview", preview.Value);
            Assert.AreEqual(0, provider.EnumValues.Single(member => member.Name == "Stable").Field.Suppressions.Count);
            Assert.AreEqual(0, provider.DisabledFileWarnings.Count);
            var expectedReferences = metadata == "public" ? [.. expectedDependencies, "MEMBER001"] : expectedDependencies;
            CollectionAssert.AreEquivalent(expectedReferences.Select(id => Snippet.Literal(id).ToDisplayString()),
                ExperimentalApiHelpers.GetMemberSuppressions(preview.Field).Select(suppression => suppression.Code.ToDisplayString()));
            var code = new TypeProviderWriter(provider).Write().Content;
            var disable = code.IndexOf("#pragma warning disable VISITOR001", StringComparison.Ordinal);
            var restore = code.IndexOf("#pragma warning restore VISITOR001", StringComparison.Ordinal);
            Assert.Greater(disable, code.IndexOf("enum Choice", StringComparison.Ordinal));
            Assert.Greater(restore, code.IndexOf("Preview", disable, StringComparison.Ordinal));
            Assert.Less(restore, code.IndexOf("Stable", restore, StringComparison.Ordinal));
        }

        // Validates the int based fixed enum
        [TestCase]
        public void BuildEnumType_ValidateIntBasedFixedEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(int));

            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("One", 1),
                ("Two", 2)
            ]);
            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);
            var fields = enumType.Fields;

            Assert.AreEqual(2, fields.Count);
            Assert.AreEqual("One", fields[0].Name);
            Assert.AreEqual("Two", fields[1].Name);
            var value1 = fields[0].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value1);
            Assert.AreEqual(1, value1?.Literal);
            var value2 = fields[1].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value2);
            Assert.AreEqual(2, value2?.Literal);
        }

        // Validates the float based fixed enum
        [TestCase]
        public void BuildEnumType_ValidateFloatBasedFixedEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(float));

            var input = InputFactory.Float32Enum("mockInputEnum", [
                ("One", 1f),
                ("Two", 2f)
            ]);
            var enumType = EnumProvider.Create(input);
            var fields = enumType.Fields;

            Assert.AreEqual(2, fields.Count);
            Assert.AreEqual("One", fields[0].Name);
            Assert.AreEqual("Two", fields[1].Name);
            // non-int based enum does not initialization values.
            Assert.IsNull(fields[0].InitializationValue);
            Assert.IsNull(fields[1].InitializationValue);
        }

        // Validates the string based fixed enum
        [TestCase]
        public void BuildEnumType_ValidateStringBasedFixedEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));

            var input = InputFactory.StringEnum("mockInputEnum",
            [
                ("One", "1"),
                ("Two", "2")
            ]);
            var enumType = EnumProvider.Create(input);
            var fields = enumType.Fields;

            Assert.AreEqual(2, fields.Count);
            Assert.AreEqual("One", fields[0].Name);
            Assert.AreEqual("Two", fields[1].Name);
            // non-int based enum does not initialization values.
            Assert.IsNull(fields[0].InitializationValue);
            Assert.IsNull(fields[1].InitializationValue);
        }

        [TestCase(false, "CosmosDbOsIpKind", false, "CosmosDBOSIPKind")]
        [TestCase(true, "IpDbOsValue", false, "IPDBOSValue")]
        [TestCase(false, "Ipv4AddressIpv6", false, "IPv4AddressIPv6")]
        [TestCase(true, "IpV4AddressIpV6", false, "IPv4AddressIPv6")]
        [TestCase(false, "IPV4AddressIPV6", false, "IPV4AddressIPV6")]
        [TestCase(true, "OsloIpsumOsmosisDbz", false, "OsloIpsumOsmosisDbz")]
        [TestCase(false, "IpKind", true, "IpKind")]
        [TestCase(false, "WidgetResponse", false, "WidgetResponse")]
        [TestCase(true, "IpResponse", false, "IPResponse")]
        public void BuildEnumType_NormalizesTypeAcronymCasing(
            bool isExtensible,
            string inputName,
            bool isExactName,
            string expectedName)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));
            var input = InputFactory.StringEnum(
                inputName,
                [("Value", "value")],
                isExtensible: isExtensible,
                isExactName: isExactName);

            var enumType = EnumProvider.Create(input);

            Assert.AreEqual(expectedName, enumType.Name);
        }

        [Test]
        public async Task BuildEnumType_BackCompatTakesPrecedenceOverAcronymNormalization()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var input = InputFactory.StringEnum("IpKind", [("Value", "value")]);

            var enumType = EnumProvider.Create(input);

            Assert.AreEqual("IpKind", enumType.Name);
        }

        [Test]
        public async Task BuildEnumType_BackCompatTakesPrecedenceAfterNamespaceUpdate()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var input = InputFactory.StringEnum(
                "IpKind",
                [("Value", "value")],
                clientNamespace: "Sample");

            var enumType = EnumProvider.Create(input);
            Assert.AreEqual("IPKind", enumType.Name);

            enumType.Update(@namespace: "Sample.Models");

            Assert.AreEqual("IpKind", enumType.Name);
            Assert.IsNotNull(enumType.LastContractView);
        }

        // Validates the api version enum
        [TestCase]
        public void BuildEnumType_ValidateApiVersionEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));

            string[] apiVersions = ["2024-07-16", "2024-07-17"];
            var input = InputFactory.Int32Enum(
                "mockInputEnum",
                apiVersions.Select((a, index) => (a, index)),
                usage: InputModelTypeUsage.ApiVersionEnum);

            var enumType = EnumProvider.Create(input);
            Assert.IsTrue(enumType is ApiVersionEnumProvider);

            var fields = enumType.Fields;
            Assert.AreEqual(2, fields.Count);
            Assert.AreEqual(apiVersions[0].ToApiVersionMemberName(), fields[0].Name);
            Assert.AreEqual(apiVersions[1].ToApiVersionMemberName(), fields[1].Name);
            Assert.AreEqual(Snippet.Literal(1), fields[0].InitializationValue);
            Assert.AreEqual(Snippet.Literal(2), fields[1].InitializationValue);
            Assert.AreEqual("ServiceVersion", enumType.Name);
        }

        // Validates the int based extensible enum
        [TestCase]
        public void BuildEnumType_ValidateIntBasedExtensibleEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(int));

            var input = InputFactory.Int32Enum("mockInputEnum",
            [
                ("One", 1),
                ("Two", 2)
            ], isExtensible: true);
            var enumType = EnumProvider.Create(input);
            var fields = enumType.Fields;
            var properties = enumType.Properties;

            // a private field + two values
            Assert.AreEqual(3, fields.Count);
            Assert.AreEqual("_value", fields[0].Name);
            Assert.AreEqual("OneValue", fields[1].Name);
            Assert.AreEqual("TwoValue", fields[2].Name);
            Assert.IsNull(fields[0].InitializationValue);
            var value1 = fields[1].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value1);
            Assert.AreEqual(1, value1?.Literal);
            var value2 = fields[2].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value2);
            Assert.AreEqual(2, value2?.Literal);

            // two properties
            Assert.AreEqual(2, properties.Count);
            Assert.AreEqual("One", properties[0].Name);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, properties[0].Modifiers);
            Assert.IsInstanceOf<AutoPropertyBody>(properties[0].Body);
            var propertyValue1 = (properties[0].Body as AutoPropertyBody)?.InitializationExpression;
            Assert.IsNotNull(propertyValue1);
            Assert.AreEqual("Two", properties[1].Name);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, properties[1].Modifiers);
            Assert.IsInstanceOf<AutoPropertyBody>(properties[1].Body);
            var propertyValue2 = (properties[1].Body as AutoPropertyBody)?.InitializationExpression;
            Assert.IsNotNull(propertyValue2);

            ValidateGetHashCodeMethod(enumType);
        }

        // Validates the float based extensible enum
        [TestCase]
        public void BuildEnumType_ValidateFloatBasedExtensibleEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(float));

            var input = InputFactory.Float32Enum("mockInputEnum",
                [
                    ("One", 1f),
                    ("Two", 2f)
                ], isExtensible: true);
            var enumType = EnumProvider.Create(input);
            var fields = enumType.Fields;
            var properties = enumType.Properties;

            // a private field + two values
            Assert.AreEqual(3, fields.Count);
            Assert.AreEqual("_value", fields[0].Name);
            Assert.AreEqual("OneValue", fields[1].Name);
            Assert.AreEqual("TwoValue", fields[2].Name);
            Assert.IsNull(fields[0].InitializationValue);
            var value1 = fields[1].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value1);
            Assert.AreEqual(1f, value1?.Literal);
            var value2 = fields[2].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value2);
            Assert.AreEqual(2f, value2?.Literal);

            // two properties
            Assert.AreEqual(2, properties.Count);
            Assert.AreEqual("One", properties[0].Name);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, properties[0].Modifiers);
            Assert.IsInstanceOf<AutoPropertyBody>(properties[0].Body);
            var propertyValue1 = (properties[0].Body as AutoPropertyBody)?.InitializationExpression;
            Assert.IsNotNull(propertyValue1);
            Assert.AreEqual("Two", properties[1].Name);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, properties[1].Modifiers);
            Assert.IsInstanceOf<AutoPropertyBody>(properties[1].Body);
            var propertyValue2 = (properties[1].Body as AutoPropertyBody)?.InitializationExpression;
            Assert.IsNotNull(propertyValue2);

            ValidateGetHashCodeMethod(enumType);
        }

        // Validates the string based extensible enum
        [TestCase]
        public void BuildEnumType_ValidateStringBasedExtensibleEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));

            var input = InputFactory.StringEnum("mockInputEnum",
                [
                    ("One", "1"),
                    ("Two", "2")
                ], isExtensible: true);
            var enumType = EnumProvider.Create(input);
            var fields = enumType.Fields;
            var properties = enumType.Properties;

            // a private field + two values
            Assert.AreEqual(3, fields.Count);
            Assert.AreEqual("_value", fields[0].Name);
            Assert.AreEqual("OneValue", fields[1].Name);
            Assert.AreEqual("TwoValue", fields[2].Name);
            Assert.IsNull(fields[0].InitializationValue);
            var value1 = fields[1].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value1);
            Assert.AreEqual("1", value1?.Literal);
            var value2 = fields[2].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value2);
            Assert.AreEqual("2", value2?.Literal);

            // two properties
            Assert.AreEqual(2, properties.Count);
            Assert.AreEqual("One", properties[0].Name);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, properties[0].Modifiers);
            Assert.IsInstanceOf<AutoPropertyBody>(properties[0].Body);
            var propertyValue1 = (properties[0].Body as AutoPropertyBody)?.InitializationExpression;
            Assert.IsNotNull(propertyValue1);
            Assert.AreEqual("Two", properties[1].Name);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, properties[1].Modifiers);
            Assert.IsInstanceOf<AutoPropertyBody>(properties[1].Body);
            var propertyValue2 = (properties[1].Body as AutoPropertyBody)?.InitializationExpression;
            Assert.IsNotNull(propertyValue2);

            ValidateGetHashCodeMethod(enumType);
        }

        [TestCase]
        public void ExtensibleStringEnum_HasNullableImplicitOperator()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));

            var input = InputFactory.StringEnum("mockInputEnum",
                [
                    ("One", "1"),
                    ("Two", "2")
                ], isExtensible: true);
            var enumType = EnumProvider.Create(input);

            // String extensible enums should have both nullable and non-nullable implicit operators
            var implicitOperators = enumType.Methods.Where(m =>
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Implicit) &&
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Operator)).ToList();

            Assert.AreEqual(2, implicitOperators.Count, "String extensible enum should have 2 implicit operators");

            // Verify we have one nullable and one non-nullable operator
#pragma warning disable CS8602 // Dereference of a possibly null reference
            var nullableCount = implicitOperators.Count(op => op.Signature.ReturnType.IsNullable);
            var nonNullableCount = implicitOperators.Count(op => !op.Signature.ReturnType.IsNullable);
#pragma warning restore CS8602

            Assert.AreEqual(1, nullableCount, "Should have exactly 1 nullable implicit operator");
            Assert.AreEqual(1, nonNullableCount, "Should have exactly 1 non-nullable implicit operator");
        }

        [TestCase]
        public void ExtensibleIntEnum_HasOnlyNonNullableImplicitOperator()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(int));

            var input = InputFactory.Int32Enum("mockInputEnum",
                [
                    ("One", 1),
                    ("Two", 2)
                ], isExtensible: true);
            var enumType = EnumProvider.Create(input);

            // Int extensible enums should only have the non-nullable implicit operator
            var implicitOperators = enumType.Methods.Where(m =>
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Implicit) &&
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Operator)).ToList();

            Assert.AreEqual(1, implicitOperators.Count, "Int extensible enum should have only 1 implicit operator");

            // Verify we have one non-nullable and zero nullable operators
#pragma warning disable CS8602 // Dereference of a possibly null reference
            var nullableCount = implicitOperators.Count(op => op.Signature.ReturnType.IsNullable);
            var nonNullableCount = implicitOperators.Count(op => !op.Signature.ReturnType.IsNullable);
#pragma warning restore CS8602

            Assert.AreEqual(0, nullableCount, "Should have no nullable implicit operators");
            Assert.AreEqual(1, nonNullableCount, "Should have exactly 1 non-nullable implicit operator");
        }

        [TestCase]
        public void ExtensibleFloatEnum_HasOnlyNonNullableImplicitOperator()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(float));

            var input = InputFactory.Float32Enum("mockInputEnum",
                [
                    ("One", 1f),
                    ("Two", 2f)
                ], isExtensible: true);
            var enumType = EnumProvider.Create(input);

            // Float extensible enums should only have the non-nullable implicit operator
            var implicitOperators = enumType.Methods.Where(m =>
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Implicit) &&
                m.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Operator)).ToList();

            Assert.AreEqual(1, implicitOperators.Count, "Float extensible enum should have only 1 implicit operator");

            // Verify we have one non-nullable and zero nullable operators
#pragma warning disable CS8602 // Dereference of a possibly null reference
            var nullableCount = implicitOperators.Count(op => op.Signature.ReturnType.IsNullable);
            var nonNullableCount = implicitOperators.Count(op => !op.Signature.ReturnType.IsNullable);
#pragma warning restore CS8602

            Assert.AreEqual(0, nullableCount, "Should have no nullable implicit operators");
            Assert.AreEqual(1, nonNullableCount, "Should have exactly 1 non-nullable implicit operator");
        }

        [Test]
        public void PublicEnumsAreIncludedInAdditionalRootTypes()
        {
            var inputEnum = InputFactory.StringEnum(
                "StringEnum",
                [("One", "1"), ("Two", "2")],
                access: "public");

            MockHelpers.LoadMockGenerator(
                inputEnumTypes: [inputEnum]);

            var enumProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "StringEnum") as EnumProvider;
            Assert.IsNotNull(enumProvider);

            var rootTypes = CodeModelGenerator.Instance.AdditionalRootTypes;
            Assert.IsTrue(rootTypes.Contains("Sample.Models.StringEnum"));

            using var session = ProviderReferenceMapAnalyzer.PrepareForGeneration(
                CodeModelGenerator.Instance.OutputLibrary.TypeProviders.ToList());
            Assert.IsTrue(enumProvider!.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public));
            Assert.IsTrue(ProviderReferenceMapAnalyzer.ShouldWriteProvider(enumProvider));
        }

        [Test]
        public void InternalModelsAreNotIncludedInAdditionalRootTypes()
        {
            var inputEnum = InputFactory.StringEnum(
                "StringEnum",
                [("One", "1"), ("Two", "2")],
                access: "internal");

            MockHelpers.LoadMockGenerator(
                inputEnumTypes: [inputEnum]);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "StringEnum") as EnumProvider;
            Assert.IsNotNull(modelProvider);

            var rootTypes = CodeModelGenerator.Instance.AdditionalRootTypes;
            Assert.IsFalse(rootTypes.Contains("Sample.Models.StringEnum"));
        }

        // Validates that int enum member order is preserved from the last contract when values are reordered
        [Test]
        public async Task BackCompat_IntEnumOrderPreserved()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Current input has values in DIFFERENT order than last contract (Default first, Recover second)
            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("Default", 0),
                ("Recover", 1),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            // Simulate the back-compat processing that CSharpGen performs after visitors
            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(2, fields.Count);

            // Order should be preserved from last contract: Recover first, Default second
            Assert.AreEqual("Recover", fields[0].Name);
            Assert.AreEqual("Default", fields[1].Name);

            // Shared members keep their explicit values from the last contract (Recover = 0, Default = 1).
            Assert.AreEqual(0, (fields[0].InitializationValue as LiteralExpression)?.Literal);
            Assert.AreEqual(1, (fields[1].InitializationValue as LiteralExpression)?.Literal);
        }

        // Validates that int enum member order is preserved and new values are appended
        [Test]
        public async Task BackCompat_IntEnumNewValueAppended()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Current input has different order AND a new value
            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("Default", 0),
                ("Recover", 1),
                ("Third", 2),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            // Simulate the back-compat processing that CSharpGen performs after visitors
            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(3, fields.Count);

            // Order should be preserved from last contract: Recover first, Default second, new value Third appended
            Assert.AreEqual("Recover", fields[0].Name);
            Assert.AreEqual("Default", fields[1].Name);
            Assert.AreEqual("Third", fields[2].Name);

            // Shared members keep their explicit values from the last contract (Recover = 0, Default = 1).
            Assert.AreEqual(0, (fields[0].InitializationValue as LiteralExpression)?.Literal);
            Assert.AreEqual(1, (fields[1].InitializationValue as LiteralExpression)?.Literal);
            // New value keeps its initialization value from the input
            var value3 = fields[2].InitializationValue as LiteralExpression;
            Assert.IsNotNull(value3);
            Assert.AreEqual(2, value3?.Literal);
        }

        // Verifies that the last contract (reconstructed from Roslyn) exposes each enum member's
        // explicit numeric value, so back-compat can preserve non-contiguous values (e.g. 100, 200,
        // 500) rather than reassigning positional ordinals.
        [Test]
        public async Task BackCompat_LastContractExposesEnumMemberValues()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("OneHundred", 100),
                ("TwoHundred", 200),
                ("FiveHundred", 500),
            ]);

            var enumType = EnumProvider.Create(input);
            enumType.EnsureBuilt();

            var lastContractFields = enumType.LastContractView?.Fields;
            Assert.IsNotNull(lastContractFields);
            Assert.AreEqual(3, lastContractFields!.Count);

            var values = lastContractFields.Select(f => (f.InitializationValue as LiteralExpression)?.Literal).ToArray();
            CollectionAssert.AreEqual(new object[] { 100, 200, 500 }, values);
        }

        [Test]
        public async Task BackCompat_IntEnumNonContiguousValuesPreserved()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("OneHundred", 100),
                ("TwoHundred", 200),
                ("FiveHundred", 500),
            ]);

            var enumType = EnumProvider.Create(input);
            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(3, fields.Count);
            Assert.AreEqual("OneHundred", fields[0].Name);
            Assert.AreEqual("TwoHundred", fields[1].Name);
            Assert.AreEqual("FiveHundred", fields[2].Name);

            // Each member keeps its exact explicit value from the last contract.
            Assert.AreEqual(100, (fields[0].InitializationValue as LiteralExpression)?.Literal);
            Assert.AreEqual(200, (fields[1].InitializationValue as LiteralExpression)?.Literal);
            Assert.AreEqual(500, (fields[2].InitializationValue as LiteralExpression)?.Literal);
        }

        // Validates that an integer enum value removed from the current spec is re-added from the
        // last contract (preserving its explicit numeric value) to keep the previously shipped API.
        [Test]
        public async Task BackCompat_IntEnumRemovedValueReadded()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Current input has values in different order and removed "Third"
            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("Default", 0),
                ("Recover", 1),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            // Simulate the back-compat processing that CSharpGen performs after visitors
            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(3, fields.Count);

            // Order preserved from last contract, and the removed "Third" is re-added at its
            // original position.
            Assert.AreEqual("Recover", fields[0].Name);
            Assert.AreEqual("Default", fields[1].Name);
            Assert.AreEqual("Third", fields[2].Name);

            // Shared members keep their explicit values from the last contract (Recover = 0, Default = 1).
            Assert.AreEqual(0, (fields[0].InitializationValue as LiteralExpression)?.Literal);
            Assert.AreEqual(1, (fields[1].InitializationValue as LiteralExpression)?.Literal);

            // The re-added member keeps its explicit numeric value from the last contract.
            var readdedValue = fields[2].InitializationValue as LiteralExpression;
            Assert.IsNotNull(readdedValue);
            Assert.AreEqual(2, readdedValue?.Literal);
        }

        // Validates that a value removed from the MIDDLE of an integer enum is re-added at its
        // original position, preserving both surrounding order and its explicit numeric value.
        [Test]
        public async Task BackCompat_IntEnumRemovedMiddleValueReadded()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Last contract: Alpha = 0, Beta = 1, Gamma = 2. Current input removes the middle "Beta".
            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("Alpha", 0),
                ("Gamma", 2),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(3, fields.Count);

            // "Beta" is re-added at its original middle position.
            Assert.AreEqual("Alpha", fields[0].Name);
            Assert.AreEqual("Beta", fields[1].Name);
            Assert.AreEqual("Gamma", fields[2].Name);

            // All members keep their explicit last-contract values (Alpha = 0, Beta = 1, Gamma = 2).
            Assert.AreEqual(0, (fields[0].InitializationValue as LiteralExpression)?.Literal);
            var betaValue = fields[1].InitializationValue as LiteralExpression;
            Assert.IsNotNull(betaValue);
            Assert.AreEqual(1, betaValue?.Literal);
            Assert.AreEqual(2, (fields[2].InitializationValue as LiteralExpression)?.Literal);
        }

        // Validates that a value removed from a long-backed integer enum is re-added with its exact
        // (potentially > int.MaxValue) numeric value preserved from the last contract.
        [Test]
        public async Task BackCompat_LongEnumRemovedValueReadded()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(long),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Last contract: Small = 0, Large = 5000000000 (> int.MaxValue). Current removes "Large".
            var input = InputFactory.Int64Enum("mockInputEnum", [
                ("Small", 0),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(2, fields.Count);

            Assert.AreEqual("Small", fields[0].Name);
            Assert.AreEqual("Large", fields[1].Name);

            // The shared member keeps its explicit last-contract value (Small = 0, as a long).
            Assert.AreEqual(0L, (fields[0].InitializationValue as LiteralExpression)?.Literal);

            // The re-added member preserves its long value exactly (not truncated to int).
            var largeValue = fields[1].InitializationValue as LiteralExpression;
            Assert.IsNotNull(largeValue);
            Assert.AreEqual(5000000000L, largeValue?.Literal);
            Assert.IsInstanceOf<long>(largeValue?.Literal);
        }

        // Validates that removed members are NOT re-added for string-backed enums, because the
        // serialized wire value is not recoverable from the last contract (only the C# ordinal is).
        [Test]
        public async Task BackCompat_StringEnumRemovedValueNotReadded()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Last contract: Recover, Default, Third. Current input removes "Third".
            var input = InputFactory.StringEnum("mockInputEnum", [
                ("Default", "default"),
                ("Recover", "recover"),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;

            // "Third" must NOT be re-added for a string-based enum; only the two current members remain.
            Assert.AreEqual(2, fields.Count);
            Assert.AreEqual("Recover", fields[0].Name);
            Assert.AreEqual("Default", fields[1].Name);
            Assert.IsFalse(fields.Any(f => f.Name == "Third"));

            // String-based enum members never carry an explicit initialization value.
            Assert.IsNull(fields[0].InitializationValue);
            Assert.IsNull(fields[1].InitializationValue);
        }

        // Validates that a member removed from an extensible (string-backed) enum is re-added from the
        // last contract. Unlike fixed string enums, an extensible enum stores its wire value in a private
        // const `<Member>Value` field, so the value is recoverable (even from a compiled assembly's
        // metadata) and the previously shipped member can be restored to avoid a source-breaking removal.
        [Test]
        public async Task BackCompat_ExtensibleEnumRemovedValueReadded()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Last contract: Default, Recover, Third. Current input removes "Third".
            var input = InputFactory.StringEnum("mockInputEnum", [
                ("Default", "default"),
                ("Recover", "recover"),
            ], isExtensible: true);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            // "Third" is re-added (appended after the current members) as a public static property.
            var properties = enumType.Properties;
            Assert.AreEqual(3, properties.Count);
            Assert.AreEqual("Default", properties[0].Name);
            Assert.AreEqual("Recover", properties[1].Name);
            Assert.AreEqual("Third", properties[2].Name);

            // The corresponding enum value carries the wire value recovered from the last contract.
            var thirdMember = enumType.EnumValues.SingleOrDefault(v => v.Name == "Third");
            Assert.IsNotNull(thirdMember);
            Assert.AreEqual("third", thirdMember!.Value);

            // Validate the full generated output, including the restored const `<Member>Value` field
            // and the preserved backing `_value` field.
            var content = new TypeProviderWriter(enumType).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        // Validates that a removed extensible enum member that was NON-public in the last contract is not
        // re-added: only public members are part of the compatibility surface, and the last-contract view
        // also surfaces non-public members (e.g. an internal member added via custom code).
        [Test]
        public async Task BackCompat_ExtensibleEnumNonPublicValueNotReadded()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Last contract: Default, Recover (public), Internal (internal). Current input removes "Internal".
            var input = InputFactory.StringEnum("mockInputEnum", [
                ("Default", "default"),
                ("Recover", "recover"),
            ], isExtensible: true);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            // The non-public "Internal" member is not part of the public contract, so it is not re-added.
            var properties = enumType.Properties;
            Assert.AreEqual(2, properties.Count);
            Assert.IsFalse(properties.Any(p => p.Name == "Internal"));
            Assert.AreEqual("Default", properties[0].Name);
            Assert.AreEqual("Recover", properties[1].Name);
            Assert.IsFalse(enumType.Fields.Any(f => f.Name == "InternalValue"));

            // Validate the full generated output; "Internal" (property and its const `InternalValue` field) is absent.
            var content = new TypeProviderWriter(enumType).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        // Validates that a removed extensible enum member is NOT re-added when its removal is accepted in
        // the ApiCompat baseline (recorded as a MembersMustExist suppression), so the generator honors the
        // intentional removal instead of resurrecting it. Runs against both the text and XML baseline
        // formats to ensure either representation of the accepted removal is honored.
        [TestCase(".txt")]
        [TestCase(".xml")]
        public async Task BackCompat_ExtensibleEnumRemovedValueNotReaddedWhenBaselineAccepts(string baselineExtension)
        {
            var baseline = Helpers.GetApiCompatBaselineFromFile(fileExtension: baselineExtension);

            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                apiCompatBaseline: baseline);

            // Last contract: Default, Recover, Third. Current input removes "Third", but the baseline
            // accepts that removal, so it must NOT be re-added.
            var input = InputFactory.StringEnum("mockInputEnum", [
                ("Default", "default"),
                ("Recover", "recover"),
            ], isExtensible: true);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var properties = enumType.Properties;
            Assert.AreEqual(2, properties.Count);
            Assert.IsFalse(properties.Any(p => p.Name == "Third"));
            Assert.AreEqual("Default", properties[0].Name);
            Assert.AreEqual("Recover", properties[1].Name);
            Assert.IsFalse(enumType.Fields.Any(f => f.Name == "ThirdValue"));

            // Validate the full generated output; "Third" (property and its const `ThirdValue` field)
            // must be absent regardless of which baseline format recorded the accepted removal.
            var content = new TypeProviderWriter(enumType).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        // Validates that when custom code already provides a member that the current spec removed (and
        // that the last contract still declares), back-compat does NOT re-add it. The custom code is left
        // as the single source of truth for that member so the generated member does not collide with it.
        [Test]
        public async Task BackCompat_ExtensibleEnumRemovedValueNotReaddedWhenProvidedByCustomCode()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Custom"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Last"));

            // Last contract: Default, Recover, Third. Current spec removes "Third", but custom code
            // provides it, so back-compat must NOT re-add "Third".
            var input = InputFactory.StringEnum("mockInputEnum", [
                ("Default", "default"),
                ("Recover", "recover"),
            ], isExtensible: true);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);
            Assert.IsNotNull(enumType.CustomCodeView);
            Assert.IsTrue(enumType.CustomCodeView!.Properties.Any(p => p.Name == "Third"));

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            // The generated provider must not re-add the custom-owned "Third" member (property or const
            // `ThirdValue` field); only the two current members remain in generated code.
            var properties = enumType.Properties;
            Assert.AreEqual(2, properties.Count);
            Assert.AreEqual("Default", properties[0].Name);
            Assert.AreEqual("Recover", properties[1].Name);
            Assert.IsFalse(properties.Any(p => p.Name == "Third"));
            Assert.IsFalse(enumType.Fields.Any(f => f.Name == "ThirdValue"));

            // Validate the full generated output as well.
            var content = new TypeProviderWriter(enumType).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        // Validates that when custom code re-declares a member that both the current spec and the last
        // contract still contain, back-compat leaves the member to the custom code (no duplicate generated
        // member) while other removed last-contract members are still restored.
        [Test]
        public async Task BackCompat_ExtensibleEnumCustomCodeMemberPreservedWhileOtherMemberRestored()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Custom"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Last"));

            // Last contract: Default, Recover, Third. Current spec keeps Default (customized) and Recover
            // but removes "Third". Custom code owns "Default", so it must not be regenerated, while the
            // removed "Third" is restored from the last contract.
            var input = InputFactory.StringEnum("mockInputEnum", [
                ("Default", "default"),
                ("Recover", "recover"),
            ], isExtensible: true);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);
            Assert.IsNotNull(enumType.CustomCodeView);
            Assert.IsTrue(enumType.CustomCodeView!.Properties.Any(p => p.Name == "Default"));

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var properties = enumType.Properties;
            // "Default" is owned by custom code so it is filtered out of generated code; "Recover" stays
            // and "Third" is restored from the last contract, appended after the current members.
            Assert.IsFalse(properties.Any(p => p.Name == "Default"));
            Assert.IsTrue(properties.Any(p => p.Name == "Recover"));
            Assert.IsTrue(properties.Any(p => p.Name == "Third"));

            var thirdMember = enumType.EnumValues.SingleOrDefault(v => v.Name == "Third");
            Assert.IsNotNull(thirdMember);
            Assert.AreEqual("third", thirdMember!.Value);
            Assert.IsTrue(enumType.Fields.Any(f => f.Name == "ThirdValue"));
        }

        // Validates that a removed integer enum member is NOT re-added when its removal is accepted
        // in the ApiCompat baseline (here recorded as an EnumValuesMustMatch suppression), so the
        // generator honors the intentional removal instead of resurrecting it.
        [Test]
        public async Task BackCompat_IntEnumRemovedValueNotReaddedWhenBaselineAccepts()
        {
            var baseline = Helpers.GetApiCompatBaselineFromFile();

            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                apiCompatBaseline: baseline);

            // Last contract: Recover, Default, Third. Current input removes "Third", but the baseline
            // accepts that removal, so it must NOT be re-added.
            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("Default", 0),
                ("Recover", 1),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(2, fields.Count);
            Assert.IsFalse(fields.Any(f => f.Name == "Third"));
            Assert.AreEqual("Recover", fields[0].Name);
            Assert.AreEqual("Default", fields[1].Name);

            // The surviving shared members keep their explicit last-contract values (Recover = 0, Default = 1).
            Assert.AreEqual(0, (fields[0].InitializationValue as LiteralExpression)?.Literal);
            Assert.AreEqual(1, (fields[1].InitializationValue as LiteralExpression)?.Literal);
        }

        // Validates that when a shared integer enum member's value was intentionally changed and the
        // baseline accepts it (recorded as an EnumValuesMustMatch suppression), back-compat honors the
        // CURRENT value instead of restoring the old last-contract value.
        [Test]
        public async Task BackCompat_IntEnumChangedValueHonoredWhenBaselineAccepts()
        {
            var baseline = Helpers.GetApiCompatBaselineFromFile();

            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                apiCompatBaseline: baseline);

            // Last contract: Recover = 0, Default = 5. Current changes Default to 1; the baseline accepts
            // the value change, so back-compat must keep the current value (1) rather than restoring 5.
            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("Default", 1),
                ("Recover", 0),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(2, fields.Count);

            // Order is preserved from the last contract: Recover first, Default second.
            Assert.AreEqual("Recover", fields[0].Name);
            Assert.AreEqual("Default", fields[1].Name);

            // Recover was unchanged, so it keeps its (identical) value of 0.
            Assert.AreEqual(0, (fields[0].InitializationValue as LiteralExpression)?.Literal);

            // Default's accepted value change is honored: the CURRENT value (1) is kept, not the old (5).
            var defaultValue = fields[1].InitializationValue as LiteralExpression;
            Assert.IsNotNull(defaultValue);
            Assert.AreEqual(1, defaultValue?.Literal);
        }

        // Validates that string enum order is also preserved from last contract
        [Test]
        public async Task BackCompat_StringEnumOrderPreserved()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Current input has values in DIFFERENT order than last contract
            var input = InputFactory.StringEnum("mockInputEnum", [
                ("Default", "default"),
                ("Recover", "recover"),
            ]);

            var enumType = EnumProvider.Create(input);

            // Simulate the back-compat processing that CSharpGen performs after visitors
            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(2, fields.Count);

            // Order should be preserved from last contract: Recover first, Default second
            Assert.AreEqual("Recover", fields[0].Name);
            Assert.AreEqual("Default", fields[1].Name);
        }

        [Test]
        public async Task BackCompat_FixedEnumUnderscoresPreserved()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("ExistingValue", 0),
                ("Other", 1),
            ]);

            var enumType = EnumProvider.Create(input);
            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(2, fields.Count);
            Assert.AreEqual("Existing_Value", fields[0].Name);
            Assert.AreEqual("Other", fields[1].Name);
        }

        [Test]
        public async Task BackCompat_FixedEnumCustomizationTakesPrecedenceOverPreservedUnderscores()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Custom"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Last"));

            var input = InputFactory.Int32Enum("mockInputEnum", [("ExistingValue", 0)]);

            var enumType = EnumProvider.Create(input);
            Assert.IsNotNull(enumType.CustomCodeView);
            Assert.AreEqual("ExistingValue", enumType.CustomCodeView!.Fields.Single().OriginalName);
            Assert.AreEqual("Customized", enumType.CustomCodeView.Fields.Single().Name);
            enumType.EnsureBuilt();
            enumType.Update(
                enumType.Methods,
                enumType.Constructors,
                enumType.Properties,
                enumType.Fields);
            enumType.ProcessTypeForBackCompatibility();

            Assert.AreEqual(0, enumType.Fields.Count);
        }

        [Test]
        public async Task BackCompat_FixedEnumAmbiguousUnderscoreMatchNotApplied()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var enumValues = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum("mockInputEnum", InputPrimitiveType.Int32, enumValues);
            enumValues.Add(InputFactory.EnumMember.Int32("ExistingValue", 0, input));
            enumValues.Add(InputFactory.EnumMember.Int32("Existing_Value", 1, input, isExactName: true));

            var enumType = EnumProvider.Create(input);
            enumType.EnsureBuilt();
            enumType.ProcessTypeForBackCompatibility();

            var fields = enumType.Fields;
            Assert.AreEqual(3, fields.Count);
            Assert.AreEqual("Existing__Value", fields[0].Name);
            Assert.AreEqual("ExistingValue", fields[1].Name);
            Assert.AreEqual("Existing_Value", fields[2].Name);
        }

        [Test]
        public async Task BackCompat_ExtensibleEnumUnderscoresPreserved()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var input = InputFactory.StringEnum("mockInputEnum", [
                ("ExistingValue", "existing"),
                ("Other", "other"),
            ], isExtensible: true);

            var enumType = EnumProvider.Create(input);

            Assert.AreEqual("_value", enumType.Fields[0].Name);
            Assert.AreEqual("Existing_ValueValue", enumType.Fields[1].Name);
            Assert.AreEqual("OtherValue", enumType.Fields[2].Name);
            Assert.AreEqual("Existing_Value", enumType.Properties[0].Name);
            Assert.AreEqual("Other", enumType.Properties[1].Name);
        }

        // Verifies that when custom code already implements the underscore-named member (e.g. the
        // user manually re-added 'Existing_Value' pointing at the generated 'ExistingValue'), the
        // underscore back-compat restoration does NOT rename the generated member. Otherwise the
        // generated member would collide with (and effectively remove) the custom implementation.
        [Test]
        public async Task BackCompat_ExtensibleEnumCustomCodeTakesPrecedenceOverPreservedUnderscores()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Custom"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Last"));

            var input = InputFactory.StringEnum("mockInputEnum", [
                ("ExistingValue", "existing"),
                ("Other", "other"),
            ], isExtensible: true);

            var enumType = EnumProvider.Create(input);
            Assert.IsNotNull(enumType.CustomCodeView);
            Assert.IsTrue(enumType.CustomCodeView!.Properties.Any(p => p.Name == "Existing_Value"));

            // The generated member keeps its non-underscore name so the custom 'Existing_Value'
            // member (which references the generated 'ExistingValue') is preserved.
            var content = new TypeProviderWriter(enumType).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        // Verifies that back-compat does NOT re-introduce enum values that have been suppressed
        // via [CodeGenSuppress] or that already exist in user-provided custom code. Without
        // filtering in ProcessTypeForBackCompatibility, the back-compat code would rebuild the
        // field set from EnumValues (which is unfiltered) and overwrite the previously-filtered
        // fields, causing the suppressed/customized values to reappear.
        [Test]
        public async Task BackCompat_FixedEnumSuppressedValueNotReadded()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(int),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Custom"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: "Last"));

            var input = InputFactory.Int32Enum("mockInputEnum", [
                ("One", 1),
                ("Two", 2),
            ]);

            var enumType = EnumProvider.Create(input);
            Assert.IsFalse(enumType is ApiVersionEnumProvider);

            // Sanity check: the custom code view must be matched.
            Assert.IsNotNull(enumType.CustomCodeView, "CustomCodeView should be loaded from the (Custom) directory.");
            Assert.AreEqual("MockInputEnum", enumType.CustomCodeView!.Name);
            // Custom code: enum { Two = 2 } with [CodeGenSuppress("One")]
            Assert.IsTrue(enumType.CustomCodeView.Fields.Any(f => f.Name == "Two"));
            Assert.IsTrue(enumType.CustomCodeView.Attributes.Any(a => a.Type.Name == "CodeGenSuppressAttribute"));

            // Simulate the production pipeline (CSharpGen.ExecuteAsync):
            // 1) EnsureBuilt to populate caches from the spec (no filtering),
            // 2) Update through the FilterAllCustomizedMembers pass to apply [CodeGenSuppress] and
            //    custom-code filtering,
            // 3) ProcessTypeForBackCompatibility to add back-compat members from the last contract.
            enumType.EnsureBuilt();
            enumType.Update(
                enumType.Methods,
                enumType.Constructors,
                enumType.Properties,
                enumType.Fields);

            // After filtering, the generated provider should not emit any enum fields:
            // 'One' is suppressed and 'Two' is provided by the user's custom enum.
            Assert.AreEqual(0, enumType.Fields.Count);

            enumType.ProcessTypeForBackCompatibility();

            // After back-compat, suppressed/customized fields must NOT be re-introduced.
            // The generated provider should still emit no fields, letting the user's custom enum
            // be the source of truth.
            Assert.AreEqual(0, enumType.Fields.Count);

            // _enumValues is kept in sync so back-compat does not leak suppressed values via the
            // EnumValues collection either.
            Assert.AreEqual(0, enumType.EnumValues.Count);
        }

        // Validates that an IsExactName-marked value on a fixed string-based enum preserves its
        // exact-case name (skipping .ToIdentifierName()) on the generated field.
        [TestCase]
        public void BuildEnumType_FixedStringEnum_IsExactNameValuePreserved()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));

            var enumValues = new System.Collections.Generic.List<InputEnumTypeValue>();
            var enumType = InputFactory.Enum(
                "mockInputEnum",
                InputPrimitiveType.String,
                enumValues);
            enumValues.Add(InputFactory.EnumMember.String("One", "1", enumType));
            enumValues.Add(InputFactory.EnumMember.String("snake_case_value", "2", enumType, isExactName: true));

            var enumProvider = EnumProvider.Create(enumType);
            var fields = enumProvider.Fields;

            Assert.AreEqual(2, fields.Count);
            // first value is not exact-name, regular casing applies
            Assert.AreEqual("One", fields[0].Name);
            // second value is exact-name, the spec name is preserved verbatim (no PascalCasing)
            Assert.AreEqual("snake_case_value", fields[1].Name);
        }

        // Validates that an IsExactName-marked value on a fixed int-based enum preserves its
        // exact-case name (skipping .ToIdentifierName()) on the generated field.
        [TestCase]
        public void BuildEnumType_FixedIntEnum_IsExactNameValuePreserved()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(int));

            var enumValues = new System.Collections.Generic.List<InputEnumTypeValue>();
            var enumType = InputFactory.Enum(
                "mockInputEnum",
                InputPrimitiveType.Int32,
                enumValues);
            enumValues.Add(InputFactory.EnumMember.Int32("One", 1, enumType));
            enumValues.Add(InputFactory.EnumMember.Int32("snake_case_value", 2, enumType, isExactName: true));

            var enumProvider = EnumProvider.Create(enumType);
            var fields = enumProvider.Fields;

            Assert.AreEqual(2, fields.Count);
            Assert.AreEqual("One", fields[0].Name);
            Assert.AreEqual("snake_case_value", fields[1].Name);
        }

        // Validates that an IsExactName-marked value on an extensible string-based enum preserves
        // its exact-case name (skipping .ToIdentifierName()) on both the generated field (with
        // the `Value` suffix appended) and the generated public property.
        [TestCase]
        public void BuildEnumType_ExtensibleStringEnum_IsExactNameValuePreserved()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));

            var enumValues = new System.Collections.Generic.List<InputEnumTypeValue>();
            var enumType = InputFactory.Enum(
                "mockInputEnum",
                InputPrimitiveType.String,
                enumValues,
                isExtensible: true);
            enumValues.Add(InputFactory.EnumMember.String("One", "1", enumType));
            enumValues.Add(InputFactory.EnumMember.String("snake_case_value", "2", enumType, isExactName: true));

            var enumProvider = EnumProvider.Create(enumType);
            var fields = enumProvider.Fields;
            var properties = enumProvider.Properties;

            // a private `_value` field + two values
            Assert.AreEqual(3, fields.Count);
            Assert.AreEqual("_value", fields[0].Name);
            Assert.AreEqual("OneValue", fields[1].Name);
            // exact-name value: name preserved verbatim, with the `Value` suffix appended
            Assert.AreEqual("snake_case_valueValue", fields[2].Name);

            Assert.AreEqual(2, properties.Count);
            Assert.AreEqual("One", properties[0].Name);
            Assert.AreEqual("snake_case_value", properties[1].Name);
        }

        [TestCase(false, "CallbackUrl", false, "CallbackUri")]
        [TestCase(true, "CallbackUrl", false, "CallbackUri")]
        [TestCase(false, "CallbackUrlValue", false, "CallbackUrlValue")]
        [TestCase(true, "CallbackUrls", false, "CallbackUrls")]
        [TestCase(false, "CallbackUrl", true, "CallbackUrl")]
        [TestCase(true, "CallbackUrl", true, "CallbackUrl")]
        public void BuildEnumType_ReplacesCompleteUrlSuffixOnValues(
            bool isExtensible,
            string valueName,
            bool isExactName,
            string expectedName)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(string));
            var enumValues = new List<InputEnumTypeValue>();
            var enumType = InputFactory.Enum(
                "mockInputEnum",
                InputPrimitiveType.String,
                enumValues,
                isExtensible: isExtensible);
            enumValues.Add(InputFactory.EnumMember.String(valueName, "value", enumType, isExactName: isExactName));

            var enumProvider = EnumProvider.Create(enumType);

            Assert.AreEqual(expectedName, enumProvider.EnumValues.Single().Name);
        }

        [TestCase(false, "Fixed")]
        [TestCase(true, "Extensible")]
        public async Task BuildEnumType_PreservesUrlSuffixFromLastContract(bool isExtensible, string testData)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData));
            var input = InputFactory.StringEnum(
                "mockInputEnum",
                [("CallbackUrl", "value")],
                isExtensible: isExtensible);

            var enumProvider = EnumProvider.Create(input);

            Assert.AreEqual("CallbackUrl", enumProvider.EnumValues.Single().Name);
        }

        // An explicitly configured (exact) member name must win over the name published in the last
        // contract, otherwise the naming override would be silently reverted by back compatibility.
        [TestCase(false, "Fixed")]
        [TestCase(true, "Extensible")]
        public async Task BuildEnumType_ExactValueNameTakesPrecedenceOverLastContract(bool isExtensible, string testData)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: (inputType) => typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData));
            var enumValues = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum(
                "mockInputEnum",
                InputPrimitiveType.String,
                enumValues,
                isExtensible: isExtensible);
            enumValues.Add(InputFactory.EnumMember.String("api_key", "value", input, isExactName: true));

            var enumProvider = EnumProvider.Create(input);

            Assert.AreEqual("api_key", enumProvider.EnumValues.Single().Name);
        }

        private static readonly (string Input, string Expected)[] AcronymMemberNames =
        [
            ("Ip", "IP"), ("Db", "DB"), ("Os", "OS"),
            ("Io", "IO"), ("HTTPClient", "HttpClient"), ("XML", "Xml"),
            ("AESKey", "AesKey"), ("ECDSAKey", "ECDsaKey"), ("ECDHKey", "ECDiffieHellmanKey"),
            ("AesKey", "AesKey"), ("ECDsaKey", "ECDsaKey"), ("ECDiffieHellmanKey", "ECDiffieHellmanKey"),
            ("ResourceID", "ResourceId"), ("VMName", "VmName"),
            ("HTTPXMLClient", "HTTPXMLClient"),
            ("Ipv4", "IPv4"), ("IpV4", "IPv4"), ("Ipv6", "IPv6"), ("IpV6", "IPv6"),
            ("IP", "IP"), ("DB", "DB"), ("OS", "OS"), ("IPv4", "IPv4"), ("IPv6", "IPv6"),
            ("IPV4", "IPV4"), ("IPV6", "IPV6"),
            ("Oslo", "Oslo"), ("Ipsum", "Ipsum"), ("Osmosis", "Osmosis"), ("dbz", "Dbz"),
            ("IpIpDbDbOsOs", "IPIPDBDBOSOS"), // cspell:ignore IPIPDBDBOSOS
            ("Ipv4IpV4Ipv6IpV6", "IPv4IPv4IPv6IPv6"),
            ("PublicIpAddress", "PublicIPAddress"), ("Ip2DbzOslo", "Ip2DbzOslo"),
            ("IpUrl", "IPUri")
        ];

        [Test]
        public void ExpandedAlgorithmEnumMembersPreserveDistinctNames([Values(false, true)] bool extensible,
            [Values(false, true)] bool exactCanonicalName)
        {
            MockHelpers.LoadMockGenerator();
            var values = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum("Keys", InputPrimitiveType.String, values, isExtensible: extensible);
            values.Add(InputFactory.EnumMember.String("ECDHKey", "ecdh", input));
            values.Add(InputFactory.EnumMember.String("ECDiffieHellmanKey", "canonical", input, isExactName: exactCanonicalName));
            var provider = EnumProvider.Create(input);

            CollectionAssert.AreEqual(new[] { "ECDHKey", "ECDiffieHellmanKey" }, provider.EnumValues.Select(value => value.Name));
            CollectionAssert.AreEqual(new[] { "ecdh", "canonical" }, provider.EnumValues.Select(value => value.Value));
            var syntax = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(new TypeProviderWriter(provider).Write().Content).GetRoot();
            var names = extensible
                ? syntax.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax>().Select(property => property.Identifier.ValueText)
                : syntax.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.EnumMemberDeclarationSyntax>().Select(member => member.Identifier.ValueText);
            Assert.AreEqual(2, names.Distinct().Count());
        }

        [Test]
        public void AcronymEnumDeclarationsPreserveIdentity([Values(false, true)] bool reverseOrder,
            [Values(false, true)] bool exactCanonicalName, [Values(false, true)] bool extensible)
        {
            var first = InputFactory.StringEnum("ECDHKey", [("First", "first")], isExtensible: extensible);
            var second = InputFactory.StringEnum("ECDiffieHellmanKey", [("Second", "second")],
                isExtensible: extensible, isExactName: exactCanonicalName);
            var wrapper = InputFactory.Model("KeyPair", properties:
            [
                InputFactory.Property("first", first, wireName: "ecdh"),
                InputFactory.Property("second", second, wireName: "canonical")
            ]);
            MockHelpers.LoadMockGenerator(inputModelTypes: [wrapper],
                inputEnumTypes: reverseOrder ? [second, first, second] : [first, second, first]);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            _ = CodeModelGenerator.Instance.OutputLibrary.TypeProviders;
            var firstProvider = factory.CreateEnum(first)!;
            var secondProvider = factory.CreateEnum(second)!;
            var wrapperProvider = factory.CreateModel(wrapper)!;

            Assert.AreEqual("ECDHKey", firstProvider.Name);
            Assert.AreEqual("ECDiffieHellmanKey", secondProvider.Name);
            Assert.AreNotEqual(firstProvider.RelativeFilePath, secondProvider.RelativeFilePath);
            Assert.AreSame(firstProvider, factory.CSharpTypeMap[wrapperProvider.Properties[0].Type]);
            Assert.AreSame(secondProvider, factory.CSharpTypeMap[wrapperProvider.Properties[1].Type]);
            Assert.AreSame(firstProvider, factory.TypeProvidersByName[firstProvider.Name]);
            Assert.AreSame(secondProvider, factory.TypeProvidersByName[secondProvider.Name]);
            Assert.AreNotEqual(new TypeProviderWriter(firstProvider).Write().Name, new TypeProviderWriter(secondProvider).Write().Name);
        }

        [TestCase("ECDiffieHellmanKey", "ECDHKey", null)]
        [TestCase("ECDiffieHellmanKeyValue", "ECDHKey", null)]
        [TestCase("Keys", "ECDHKey", "ECDiffieHellmanKeyValue")]
        [TestCase("Keys", "ECDiffieHellmanKey", "ECDHKeyValue")]
        public void AlgorithmEnumCorrectionsReserveAllGeneratedSymbols(string typeName, string firstName, string? secondName)
        {
            MockHelpers.LoadMockGenerator();
            var values = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum(typeName, InputPrimitiveType.String, values, isExtensible: true);
            values.Add(InputFactory.EnumMember.String(firstName, "first", input));
            if (secondName != null)
            {
                values.Add(InputFactory.EnumMember.String(secondName, "second", input));
            }
            var provider = EnumProvider.Create(input);
            var expectedNames = secondName is null ? new[] { firstName } : new[] { firstName, secondName };
            CollectionAssert.AreEqual(expectedNames, provider.EnumValues.Select(value => value.Name));
            var symbolNames = provider.Properties.Select(property => property.Name)
                .Concat(provider.Fields.Select(field => field.Name)).Append(provider.Name).ToArray();

            Assert.AreEqual(symbolNames.Length, symbolNames.Distinct(StringComparer.Ordinal).Count());
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [TestCase(false, "ECDiffieHellmanKey")]
        [TestCase(true, "ECDiffieHellmanKey")]
        [TestCase(true, "ECDiffieHellmanKeyValue")]
        public void EnumTypeCorrectionsReserveUnchangedMembers(bool extensible, string memberName)
        {
            var input = InputFactory.StringEnum("ECDHKey" + (memberName.EndsWith("Value", StringComparison.Ordinal) ? "Value" : ""),
                [(memberName.EndsWith("Value", StringComparison.Ordinal) ? memberName[..^5] : memberName, "wire")],
                isExtensible: extensible);
            MockHelpers.LoadMockGenerator(inputEnumTypes: [input]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;
            var symbolNames = provider.EnumValues.Select(value => value.Name)
                .Concat(extensible ? provider.Fields.Select(field => field.Name) : []).Append(provider.Name).ToArray();

            Assert.AreEqual(input.Name, provider.Name);
            Assert.AreEqual(symbolNames.Length, symbolNames.Distinct(StringComparer.Ordinal).Count());
            Assert.AreEqual("wire", provider.EnumValues.Single().Value);
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [TestCase("Property")]
        [TestCase("Field")]
        public async Task EnumCorrectionsPreserveCustomMemberOwnership(string customKind)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(customKind));
            var input = InputFactory.StringEnum("Keys", [("ECDHKey", "first"), ("Other", "second")], isExtensible: true);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.Update(provider.Methods, provider.Constructors, provider.Properties, provider.Fields);

            Assert.AreEqual(customKind == "Property" ? "Other" : "OtherValue",
                customKind == "Property" ? provider.CustomCodeView!.Properties.Single().OriginalName : provider.CustomCodeView!.Fields.Single().OriginalName);
            Assert.AreEqual("ECDHKey", provider.EnumValues[0].Name);
            Assert.AreEqual("first", provider.EnumValues[0].Value);
            Assert.IsTrue(provider.Properties.Any(property => property.Name == "ECDHKey"));
            Assert.IsTrue(provider.Fields.Any(field => field.Name == "ECDHKeyValue"));
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [TestCase(false, "Fixed")]
        [TestCase(true, "Extensible")]
        public async Task LegacyEnumMemberSpellingPreservesPublishedNames(bool extensible, string fixture)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync(fixture));
            var input = InputFactory.StringEnum("LegacyValues", [("PublicIpECDHKey", "wire")], isExtensible: extensible);
            var provider = EnumProvider.Create(input);

            Assert.AreEqual("PublicIPECDHKey", provider.EnumValues.Single().Name);
            Assert.AreEqual("wire", provider.EnumValues.Single().Value);
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [TestCase(false, "Fixed")]
        [TestCase(true, "Extensible")]
        public async Task LegacyEnumCustomizationsPreserveInputIdentity(bool extensible, string fixture)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(fixture));
            var input = InputFactory.Int32Enum("Keys", [("PublicIpHTTPKey", 42)], isExtensible: extensible);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.Update(provider.Methods, provider.Constructors, provider.Properties, provider.Fields);

            Assert.AreEqual(extensible ? "PublicIPHTTPKey" : "CustomKey", provider.EnumValues.Single().Name);
            Assert.AreEqual(42, provider.EnumValues.Single().Value);
            if (extensible)
            {
                Assert.IsEmpty(provider.Properties);
                Assert.IsTrue(provider.Fields.Any(field => field.Name == "PublicIPHTTPKeyValue"));
            }
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public async Task LegacyEnumTargetsRetainOtherMemberOwnership()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var input = InputFactory.StringEnum("Keys",
                [("SourceECDHKey", "first"), ("PublicIpHTTPKey", "second")], isExtensible: true);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.Update(provider.Methods, provider.Constructors, provider.Properties, provider.Fields);

            Assert.IsTrue(provider.Properties.Any(property => property.Name == "SourceECDHKey"));
            Assert.AreEqual("first", provider.EnumValues[0].Value);
            Assert.IsTrue(provider.Fields.Any(field => field.Name == "SourceECDHKeyValue"));
        }

        [Test]
        public async Task EnclosingEnumBackoffPreservesHistoricalContract([Values(false, true)] bool extensible)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var input = InputFactory.StringEnum("PublicIpHTTPKey", [("PublicIPHttpKey", "wire")], isExtensible: extensible);
            var provider = EnumProvider.Create(input);

            Assert.AreEqual("PublicIPHTTPKey", provider.Name);
            Assert.IsNotNull(provider.LastContractView);
            Assert.AreEqual("wire", provider.EnumValues.Single().Value);
        }

        [Test]
        public async Task FixedToStructCustomizationsReserveBackingSymbols()
        {
            var input = InputFactory.StringEnum("Keys", [("ECDHKey", "first"), ("ECDiffieHellmanKeyValue", "second")]);
            await MockHelpers.LoadMockGeneratorAsync(inputEnumTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;

            Assert.IsInstanceOf<ExtensibleEnumProvider>(provider);
            Assert.IsFalse(provider.IsExtensible);
            CollectionAssert.AreEqual(new[] { "ECDHKey", "ECDiffieHellmanKeyValue" }, provider.EnumValues.Select(value => value.Name));
            var symbols = provider.Properties.Select(property => property.Name).Concat(provider.Fields.Select(field => field.Name)).ToArray();
            Assert.AreEqual(symbols.Length, symbols.Distinct().Count());
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public async Task CustomizedStructIdentityReservesPrivateBackingNames()
        {
            var input = InputFactory.StringEnum("ECDHKeyValue",
                [("ECDiffieHellmanKey", "first"), ("ECDiffieHellmanKeyValue1", "second")]);
            await MockHelpers.LoadMockGeneratorAsync(inputEnumTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;
            var first = provider.EnumValues[0];
            var symbols = provider.Properties.Select(property => property.Name)
                .Concat(provider.Fields.Select(field => field.Name))
                .Concat(provider.CustomCodeView!.Methods.Where(method => method.Signature.ExplicitInterface is null)
                    .Select(method => method.Signature.Name)).Append(provider.Name).ToArray();

            Assert.AreEqual("ECDiffieHellmanKeyValue", provider.Name);
            Assert.IsNotNull(provider.CustomCodeView);
            Assert.AreEqual("ECDiffieHellmanKey", first.Name);
            Assert.AreEqual("first", first.Value);
            Assert.AreEqual(symbols.Length, symbols.Distinct().Count());
            StringAssert.Contains(first.Field.Name,
                ((AutoPropertyBody)provider.Properties[0].Body).InitializationExpression!.ToDisplayString());
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public async Task EnumFallbackReservesCustomAndSiblingNames(
            [Values(false, true)] bool extensible, [Values(false, true)] bool legacyTaken)
        {
            var input = InputFactory.StringEnum("Keys",
                [("PublicIpHTTPKey", "first"), ("PublicIPHttpKey", "second")], isExtensible: extensible);
            Compilation? customization = null;
            await MockHelpers.LoadMockGeneratorAsync(inputEnumTypes: [input],
                compilation: async () => customization = await Helpers.GetCompilationFromDirectoryAsync(legacyTaken ? "LegacyTaken" : null));
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;
            var output = new TypeProviderWriter(provider).Write();
            var argument = new TypeProviderWriter(new ArgumentDefinition()).Write();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = customization!.RemoveAllSyntaxTrees().WithReferences(references)
                .AddSyntaxTrees(customization.SyntaxTrees.Where(tree => tree.FilePath.EndsWith("Keys.cs", StringComparison.Ordinal)))
                .AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(output.Content),
                    Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(argument.Content));
            using var stream = new System.IO.MemoryStream();
            var emitted = compilation.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var type = System.Reflection.Assembly.Load(stream.ToArray()).GetType(provider.Type.FullyQualifiedName)!;

            var expectedName = legacyTaken ? "PublicIpHTTPKey1" : "PublicIPHTTPKey";
            CollectionAssert.AreEqual(new[] { expectedName, "PublicIPHttpKey" }, provider.EnumValues.Select(value => value.Name));
            Assert.AreEqual("first", type.GetProperty(expectedName)!.GetValue(null)!.ToString());
            Assert.AreEqual("second", type.GetProperty("PublicIPHttpKey")!.GetValue(null)!.ToString());
        }

        [Test]
        public async Task EnumProjectionRespectsContractNameComparison(
            [Values(false, true)] bool extensible, [Values(false, true)] bool reverseOrder)
        {
            var values = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum("Keys", InputPrimitiveType.String, values, isExtensible: extensible);
            values.Add(InputFactory.EnumMember.String("Existing", "existing", input));
            values.Add(InputFactory.EnumMember.String("ECDHKey", "ecdh", input));
            values.Add(InputFactory.EnumMember.String("EcdiffieHellmanKey", "canonical", input, isExactName: true));
            if (reverseOrder)
            {
                values.Reverse();
            }
            await MockHelpers.LoadMockGeneratorAsync(inputEnumTypes: [input],
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;
            Assert.IsNotNull(provider.LastContractView);
            provider.EnsureBuilt();
            provider.ProcessTypeForBackCompatibility();
            var output = new TypeProviderWriter(provider).Write();
            var argument = new TypeProviderWriter(new ArgumentDefinition()).Write();
            var compilation = await Helpers.GetCompilationFromSourceFilesAsync([(output.Name, output.Content), (argument.Name, argument.Content)]);
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            compilation = compilation.RemoveAllSyntaxTrees().WithReferences(references)
                .AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(output.Content),
                    Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(argument.Content));
            using var stream = new System.IO.MemoryStream();
            var emitted = compilation.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var type = System.Reflection.Assembly.Load(stream.ToArray()).GetType(provider.Type.FullyQualifiedName)!;

            var expectedName = extensible ? "ECDiffieHellmanKey" : "ECDHKey";
            Assert.AreEqual(expectedName, provider.EnumValues.Single(value => Equals(value.Value, "ecdh")).Name);
            Assert.AreEqual("EcdiffieHellmanKey", provider.EnumValues.Single(value => Equals(value.Value, "canonical")).Name);
            if (extensible)
            {
                Assert.AreEqual("ecdh", type.GetProperty(expectedName)!.GetValue(null)!.ToString());
                Assert.AreEqual("canonical", type.GetProperty("EcdiffieHellmanKey")!.GetValue(null)!.ToString());
            }
            else
            {
                Assert.AreNotEqual(Enum.Parse(type, expectedName), Enum.Parse(type, "EcdiffieHellmanKey"));
            }
        }

        [Test]
        public void EnumFallbackReservesExactMemberNames([Values(false, true)] bool reverseOrder)
        {
            var values = new List<InputEnumTypeValue>();
            var first = InputFactory.Enum("HTTPKey", InputPrimitiveType.String, values, isExtensible: true);
            values.Add(InputFactory.EnumMember.String("HTTPKey1", "first", first, isExactName: true));
            var second = InputFactory.StringEnum("HttpKey", [("Value", "second")], isExtensible: true);
            MockHelpers.LoadMockGenerator(inputEnumTypes: reverseOrder ? [second, first] : [first, second]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(first)!;
            var symbols = provider.Properties.Select(property => property.Name)
                .Concat(provider.Fields.Select(field => field.Name)).Append(provider.Name).ToArray();

            Assert.AreEqual("HTTPKey2", provider.Name);
            Assert.AreEqual("HTTPKey1", provider.EnumValues.Single().Name);
            Assert.AreEqual("first", provider.EnumValues.Single().Value);
            Assert.AreEqual(symbols.Length, symbols.Distinct().Count());
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public async Task EnumCorrectionsReserveCustomMethods([Values("Member", "Backing")] string fixture,
            [Values(false, true)] bool extensible, [Values(false, true)] bool previousContract)
        {
            var input = InputFactory.StringEnum("Keys", [("IoStream", "wire")], isExtensible: extensible);
            await MockHelpers.LoadMockGeneratorAsync(inputEnumTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(fixture),
                lastContractCompilation: previousContract ? () => Helpers.GetCompilationFromDirectoryAsync("Published") : null);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;

            Assert.AreEqual("IoStream", provider.EnumValues.Single().Name);
            Assert.AreEqual("wire", provider.EnumValues.Single().Value);
            Assert.IsTrue(provider.Fields.Any(field => field.Name == "IoStreamValue"));
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public async Task EnumCorrectionsReserveCustomBackingProperties([Values(false, true)] bool extensible)
        {
            var input = InputFactory.StringEnum("Keys", [("IoStream", "wire")], isExtensible: extensible);
            await MockHelpers.LoadMockGeneratorAsync(inputEnumTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;
            var symbols = provider.Properties.Select(property => property.Name)
                .Concat(provider.Fields.Select(field => field.Name))
                .Concat(provider.CustomCodeView!.Properties.Select(property => property.Name)).ToArray();

            Assert.AreEqual("IoStream", provider.EnumValues.Single().Name);
            Assert.AreEqual("wire", provider.EnumValues.Single().Value);
            Assert.AreEqual(symbols.Length, symbols.Distinct().Count());
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InternalEnumPreservesAcronymCasing(bool isExtensible)
        {
            MockHelpers.LoadMockGenerator();
            var input = InputFactory.Int32Enum("HTTPStatus", [("IoStream", 1)],
                access: "internal", isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);

            Assert.AreEqual("HTTPStatus", provider.Name);
            Assert.AreEqual("IoStream", provider.EnumValues.Single().Name);
        }

        [Test]
        public async Task InternalPartialPreservesEffectiveEnumMemberScope([Values(false, true)] bool extensible)
        {
            Compilation? compilation = null;
            var input = InputFactory.StringEnum("DataType", [("JSON", "JSON"), ("Ip", "ip")], isExtensible: extensible,
                clientNamespace: "Azure.Security.Attestation");
            await MockHelpers.LoadMockGeneratorAsync(inputEnumTypes: [input],
                compilation: async () => compilation = await Helpers.GetCompilationFromDirectoryAsync());
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;
            var output = new TypeProviderWriter(provider).Write().Content;

            Assert.AreNotEqual("internal", input.Access);
            Assert.IsTrue(provider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Internal));
            CollectionAssert.AreEqual(new[] { "JSON", "IP" }, provider.EnumValues.Select(value => value.Name));
            Assert.AreEqual("JSON", provider.EnumValues.Single(value => value.Name == "JSON").Value);
            var sourceTrees = compilation!.SyntaxTrees.Where(tree =>
                System.IO.Path.GetFileName(tree.FilePath).StartsWith("CodeGen", StringComparison.Ordinal) ||
                tree.FilePath.EndsWith("DataType.cs", StringComparison.Ordinal)).ToArray();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var complete = compilation.RemoveAllSyntaxTrees().WithReferences(references).AddSyntaxTrees(sourceTrees)
                .AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(output));
            Assert.IsEmpty(complete.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()));
        }

        [TestCase("PiiCategory")]
        [TestCase("PiiCategoriesExclude")]
        public void MixedDomainTokenNamesRemainIntactInEnumOutput(string typeName)
        {
            var input = InputFactory.StringEnum(typeName,
            [
                ("AzureIoTConnectionString", "AzureIoTConnectionString"),
                ("URL", "URL"),
                ("IoStream", "ioStream"),
                ("IoIP", "adjacent")
            ], isExtensible: true);
            MockHelpers.LoadMockGenerator(inputEnumTypes: [input]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(input)!;
            var output = new TypeProviderWriter(provider).Write().Content;

            CollectionAssert.AreEqual(new[] { "AzureIoTConnectionString", "Url", "IOStream", "IOIP" },
                provider.EnumValues.Select(value => value.Name));
            CollectionAssert.AreEqual(input.Values.Select(value => value.Value), provider.EnumValues.Select(value => value.Value));
            StringAssert.Contains("AzureIoTConnectionStringValue = \"AzureIoTConnectionString\"", output);
            StringAssert.DoesNotContain("AzureIOTConnectionString", output);
            StringAssert.Contains("UrlValue = \"URL\"", output);
        }

        [Test]
        public void BuildEnumType_NormalizesMemberAcronyms(
            [Values(false, true)] bool isExtensible,
            [Values(false, true)] bool isNumeric,
            [Values(false, true)] bool isExactName,
            [ValueSource(nameof(AcronymMemberNames))] (string Input, string Expected) name)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: _ => isNumeric ? typeof(int) : typeof(string));
            var values = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum("mockInputEnum",
                isNumeric ? InputPrimitiveType.Int32 : InputPrimitiveType.String,
                values, isExtensible: isExtensible);
            values.Add(isNumeric
                ? InputFactory.EnumMember.Int32(name.Input, 42, input, isExactName: isExactName)
                : InputFactory.EnumMember.String(name.Input, "wire-" + name.Input, input, isExactName: isExactName));
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.ProcessTypeForBackCompatibility();

            var expectedName = isExactName ? name.Input : name.Expected;
            var member = provider.EnumValues.Single();
            Assert.AreEqual(expectedName, member.Name);
            Assert.AreEqual(isNumeric ? (object)42 : "wire-" + name.Input, member.Value);
            Assert.AreEqual(expectedName + (isExtensible ? "Value" : ""), member.Field.Name);
            if (isNumeric || isExtensible)
            {
                Assert.AreEqual(member.Value, ((LiteralExpression)member.Field.InitializationValue!).Literal);
            }
            if (isExtensible)
            {
                var property = provider.Properties.Single();
                Assert.AreEqual(expectedName, property.Name);
                StringAssert.Contains(member.Field.Name, ((AutoPropertyBody)property.Body).InitializationExpression!.ToDisplayString());
            }
        }

        [TestCase(false, "Fixed", false)]
        [TestCase(false, "Fixed", true)]
        [TestCase(true, "Extensible", false)]
        [TestCase(true, "Extensible", true)]
        public async Task BuildEnumType_PreservesPublishedMemberAcronyms(bool isExtensible, string testData, bool alternateSpelling)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: _ => typeof(int),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData));
            var input = InputFactory.Int32Enum("mockInputEnum",
            [
                ("Ip", 1), ("Db", 2), ("Os", 3),
                (alternateSpelling ? "IpV4" : "Ipv4", 4),
                (alternateSpelling ? "Ipv6" : "IpV6", 6),
                ("IpUrl", 7), ("NewIp", 8)
            ], isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.ProcessTypeForBackCompatibility();

            CollectionAssert.AreEqual(new[] { "Ip", "Db", "Os", "Ipv4", "IpV6", "IpUri", "NewIP" },
                provider.EnumValues.Select(v => v.Name));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 6, 7, 8 }, provider.EnumValues.Select(v => v.Value));
            if (isExtensible)
            {
                CollectionAssert.AreEqual(provider.EnumValues.Select(v => v.Name), provider.Properties.Select(p => p.Name));
                CollectionAssert.AreEqual(provider.EnumValues.Select(v => v.Name + "Value"), provider.Fields.Skip(1).Select(f => f.Name));
            }
            else
            {
                CollectionAssert.AreEqual(provider.EnumValues.Select(v => v.Name), provider.Fields.Select(f => f.Name));
            }
        }

        [Test]
        public async Task ExtensibleProjectionPreservesFixedContractMemberNames(
            [Values(false, true)] bool referencedContract, [Values(false, true)] bool fixedContract)
        {
            MockHelpers.LoadMockGenerator();
            var contract = await Helpers.GetCompilationFromDirectoryAsync(fixedContract ? "Fixed" : "Struct");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
            var contractTrees = contract.SyntaxTrees.Where(tree =>
                tree.FilePath.EndsWith("ConnectionGroup.cs", StringComparison.Ordinal)).ToArray();
            contract = contract.RemoveAllSyntaxTrees().WithReferences(references).AddSyntaxTrees(contractTrees);
            if (referencedContract)
            {
                using var image = new System.IO.MemoryStream();
                var result = contract.Emit(image);
                Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
                contract = (await Helpers.GetCompilationFromSourceFilesAsync([])).RemoveAllSyntaxTrees()
                    .WithAssemblyName("ContractReferences").WithReferences(references)
                    .AddReferences(MetadataReference.CreateFromImage(image.ToArray()));
            }
            await MockHelpers.LoadMockGeneratorAsync(lastContractCompilation: () => Task.FromResult(contract));
            var input = InputFactory.StringEnum("ConnectionGroup",
                [("NoSQL", "NoSQL"), ("JSON", "JSON"), ("AKSLongTermSupport", "AKSLongTermSupport"), ("NewJSON", "new-json")], isExtensible: true);
            var provider = EnumProvider.Create(input);

            Assert.AreEqual(fixedContract, provider.LastContractView!.IsEnum);
            if (fixedContract)
            {
                CollectionAssert.AreEqual(new[] { "NoSQL", "JSON", "AKSLongTermSupport" }, provider.LastContractView.Fields.Select(field => field.Name));
            }
            else
            {
                Assert.IsTrue(provider.LastContractView.Fields.Any(field => field.Name == "NewJSON"));
            }
            CollectionAssert.AreEqual(new[] { "NoSQL", "JSON", "AKSLongTermSupport", "NewJson" }, provider.EnumValues.Select(value => value.Name));
            CollectionAssert.AreEqual(new[] { "NoSQL", "JSON", "AKSLongTermSupport", "new-json" }, provider.EnumValues.Select(value => value.Value));
            var output = new TypeProviderWriter(provider).Write();
            var argument = new TypeProviderWriter(new ArgumentDefinition()).Write();
            var compilation = (await Helpers.GetCompilationFromSourceFilesAsync([(output.Name, output.Content), (argument.Name, argument.Content)]))
                .RemoveAllSyntaxTrees().WithReferences(references)
                .AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(output.Content),
                    Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(argument.Content));
            using var stream = new System.IO.MemoryStream();
            var emitted = compilation.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var type = System.Reflection.Assembly.Load(stream.ToArray()).GetType(provider.Type.FullyQualifiedName)!;
            Assert.AreEqual("NoSQL", type.GetProperty("NoSQL")!.GetValue(null)!.ToString());
            Assert.AreEqual("JSON", type.GetProperty("JSON")!.GetValue(null)!.ToString());
            Assert.AreEqual("AKSLongTermSupport", type.GetProperty("AKSLongTermSupport")!.GetValue(null)!.ToString());
            Assert.AreEqual("new-json", type.GetProperty("NewJson")!.GetValue(null)!.ToString());
        }

        [TestCase(false, "Fixed", false)]
        [TestCase(false, "Fixed", true)]
        [TestCase(true, "Extensible", false)]
        [TestCase(true, "Extensible", true)]
        public async Task BuildEnumType_PreservesAcronymCustomizations(bool isExtensible, string testData, bool hasLastContract)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: _ => typeof(int),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData),
                lastContractCompilation: hasLastContract
                    ? async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData, method: nameof(BuildEnumType_PreservesPublishedMemberAcronyms))
                    : null);
            var input = InputFactory.Int32Enum("mockInputEnum",
            [
                ("Ip", 1), ("Db", 2), ("Os", 3), ("Ipv4", 4), ("IpV6", 6), ("IpUrl", 7), ("NewIp", 8),
                ("PrivateIp", 9)
            ], isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.Update(provider.Methods, provider.Constructors, provider.Properties, provider.Fields);
            provider.ProcessTypeForBackCompatibility();

            Assert.IsNotNull(provider.CustomCodeView);
            var ipv4Name = hasLastContract || isExtensible ? "Ipv4" : "IPv4";
            var ipv6Name = hasLastContract ? "IpV6" : "IPv6";
            var uriName = hasLastContract ? "IpUri" : "IPUri";
            if (isExtensible)
            {
                CollectionAssert.AreEqual(new[] { ipv4Name, ipv6Name, uriName, "NewIP" }, provider.Properties.Select(p => p.Name));
                CollectionAssert.AreEqual(new[] { "_value", "IpValue", "DbValue", "OsValue", ipv6Name + "Value", uriName + "Value", "NewIPValue", "PrivateIpValue" },
                    provider.Fields.Select(f => f.Name));
            }
            else
            {
                CollectionAssert.AreEqual(new[] { ipv4Name, ipv6Name, uriName, "NewIP" }, provider.Fields.Select(f => f.Name));
            }
        }

        [Test]
        public void BuildEnumType_AcronymNormalizationPreservesDistinctNames(
            [Values(false, true)] bool isExtensible,
            [Values(false, true)] bool reverseOrder,
            [Values("IP", "IpV4")] string otherName)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: _ => typeof(int));
            var firstName = otherName == "IP" ? "Ip" : "Ipv4";
            var values = new[] { (firstName, 1), (otherName, 2) };
            var input = InputFactory.Int32Enum("mockInputEnum",
                reverseOrder ? values.Reverse() : values, isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);

            CollectionAssert.AreEqual(reverseOrder ? new[] { otherName, firstName } : new[] { firstName, otherName },
                provider.EnumValues.Select(v => v.Name));
            Assert.AreEqual(2, provider.EnumValues.Select(v => v.Name).Distinct().Count());
            CollectionAssert.AreEqual(reverseOrder ? new[] { 2, 1 } : new[] { 1, 2 }, provider.EnumValues.Select(v => v.Value));
        }

        [Test]
        public void BuildEnumType_AcronymNormalizationPreservesDistinctExactMember(
            [Values(false, true)] bool isExtensible)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: _ => typeof(int));
            var values = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum("mockInputEnum", InputPrimitiveType.Int32, values, isExtensible: isExtensible);
            values.Add(InputFactory.EnumMember.Int32("Ipv4", 1, input));
            values.Add(InputFactory.EnumMember.Int32("IPv4", 2, input, isExactName: true));
            var provider = EnumProvider.Create(input);

            CollectionAssert.AreEqual(new[] { "Ipv4", "IPv4" }, provider.EnumValues.Select(v => v.Name));
        }

        [Test]
        public void BuildEnumType_AcronymNormalizationPreservesEnclosingTypeName(
            [Values(false, true)] bool isExtensible)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: _ => typeof(int));
            var input = InputFactory.Int32Enum("IP", [("Ip", 1)], isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);

            Assert.AreEqual("IP", provider.Name);
            Assert.AreEqual("Ip", provider.EnumValues.Single().Name);
        }

        [TestCase("Ip", "IPValue")]
        [TestCase("IpValue", "IP")]
        public void BuildEnumType_AcronymNormalizationPreservesBackingFieldNames(string firstName, string secondName)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: _ => typeof(int));
            var input = InputFactory.Int32Enum("mockInputEnum", [(firstName, 1), (secondName, 2)], isExtensible: true);
            var provider = EnumProvider.Create(input);

            CollectionAssert.AreEqual(
                firstName == "Ip" ? new[] { "Ip", "IPValue" } : new[] { "IpValue", "IP" },
                provider.Properties.Select(p => p.Name));
        }

        [TestCase(false, "String")]
        [TestCase(true, "Numeric")]
        public async Task BuildEnumType_AcronymNormalizationAllowsMatchingRestoredDeclarations(bool isNumeric, string testData)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: _ => isNumeric ? typeof(int) : typeof(string),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData));
            var input = isNumeric
                ? InputFactory.Int32Enum("mockInputEnum",
                    [("IpValue", 10), ("Db", 20), ("Os", 30), ("NewIp", 40)], isExtensible: true)
                : InputFactory.StringEnum("mockInputEnum",
                    [("IpValue", "new-ip-value"), ("Db", "new-db"), ("Os", "os"), ("NewIp", "new-ip")], isExtensible: true);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.ProcessTypeForBackCompatibility();

            CollectionAssert.AreEqual(new[] { "IPValue", "DB", "OS", "NewIP", "IP", "DBValue" },
                provider.EnumValues.Select(v => v.Name));
            CollectionAssert.AreEqual(
                isNumeric ? new object[] { 10, 20, 30, 40, 1, 2 } : new object[] { "new-ip-value", "new-db", "os", "new-ip", "published-ip", "published-db-value" },
                provider.EnumValues.Select(v => v.Value));
            CollectionAssert.AreEqual(provider.EnumValues.Select(v => v.Name), provider.Properties.Select(p => p.Name));
            CollectionAssert.AreEqual(provider.EnumValues.Select(v => v.Name + "Value"), provider.Fields.Skip(1).Select(f => f.Name));
            var declarations = provider.Properties.Select(p => p.Name).Concat(provider.Fields.Select(f => f.Name)).ToArray();
            Assert.Greater(declarations.Length, declarations.Distinct(StringComparer.Ordinal).Count());
        }

        [TestCase(false, "Fixed", "Ip")]
        [TestCase(true, "Extensible", "Ip")]
        [TestCase(true, "Extensible", "Os")]
        [TestCase(true, "Extensible", "Ipv4")]
        public async Task BuildEnumType_AcronymNormalizationAllowsMatchingCustomDeclarations(bool isExtensible, string testData, string memberName)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: _ => typeof(int),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData));
            var input = InputFactory.Int32Enum("mockInputEnum", [(memberName, 1), ("Db", 2)], isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.Update(provider.Methods, provider.Constructors, provider.Properties, provider.Fields);
            provider.ProcessTypeForBackCompatibility();

            var normalizedName = memberName == "Ip" ? "Ip" : memberName == "Os" ? "OS" : "Ipv4";
            Assert.AreEqual(normalizedName, provider.EnumValues[0].Name);
            Assert.AreEqual(1, provider.EnumValues[0].Value);
            Assert.AreEqual(2, provider.EnumValues[1].Value);
            if (memberName == "Ip")
            {
                Assert.IsTrue(isExtensible
                    ? provider.Properties.Any(property => property.Name == "Ip")
                    : provider.Fields.Any(field => field.Name == "Ip"));
            }
            if (isExtensible)
            {
                var symbols = provider.Properties.Select(property => property.Name)
                    .Concat(provider.Fields.Select(field => field.Name))
                    .Concat(provider.CustomCodeView!.Properties.Select(property => property.Name)).ToArray();
                Assert.AreEqual(symbols.Length, symbols.Distinct().Count());
            }
        }

        [TestCase(false, "Fixed")]
        [TestCase(true, "Extensible")]
        public async Task BuildEnumType_CustomizationCachesFollowIdentityChanges(bool isExtensible, string testData)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: _ => typeof(int),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData));
            var input = InputFactory.Int32Enum("mockInputEnum",
                [("Ip", 1), ("Os", 3), ("Ipv4", 4)], isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);

            CollectionAssert.AreEqual(new[] { "IP", "OS", "IPv4" }, provider.EnumValues.Select(v => v.Name));

            provider.Update(name: "Renamed", reset: true);

            Assert.IsNotNull(provider.CustomCodeView);
            CollectionAssert.AreEqual(new[] { "Ip", "OS", isExtensible ? "Ipv4" : "IPv4" }, provider.EnumValues.Select(v => v.Name));
            if (isExtensible)
            {
                Assert.IsTrue(provider.Fields.Any(field => field.Name == "Ipv4Value"));
                Assert.IsFalse(provider.Fields.Any(field => field.Name == "IPv4Value"));
            }
        }

        [TestCase(false, "Fixed")]
        [TestCase(true, "Extensible")]
        public async Task BuildEnumType_AcronymCustomizationTakesPrecedenceOverPublishedCasing(bool isExtensible, string testData)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: _ => typeof(int),
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(parameters: testData),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    parameters: testData, method: nameof(BuildEnumType_PreservesPublishedMemberAcronyms)));
            var input = InputFactory.Int32Enum("mockInputEnum",
            [
                ("Ip", 1), ("Db", 2), ("Os", 3), ("IpV4", 4), ("IpV6", 6), ("IpUrl", 7)
            ], isExtensible: isExtensible);
            var provider = EnumProvider.Create(input);
            provider.EnsureBuilt();
            provider.Update(provider.Methods, provider.Constructors, provider.Properties, provider.Fields);
            provider.ProcessTypeForBackCompatibility();

            CollectionAssert.AreEqual(new[] { "Db", "Os", "IpV6", "IpUri" },
                isExtensible ? provider.Properties.Select(p => p.Name) : provider.Fields.Select(f => f.Name));
            if (isExtensible)
            {
                CollectionAssert.AreEqual(new[] { "_value", "IPValue", "DbValue", "OsValue", "IpV4Value", "IpV6Value", "IpUriValue" },
                    provider.Fields.Select(f => f.Name));
            }
        }

        private static void ValidateGetHashCodeMethod(EnumProvider enumType)
        {
            var getHashCodeMethod = enumType.Methods.Single(m => m.Signature.Name == "GetHashCode");
            Assert.IsNotNull(getHashCodeMethod);
            Assert.AreEqual(1, getHashCodeMethod.Signature.Attributes.Count);
            Assert.AreEqual(
                "global::System.ComponentModel.EditorBrowsableAttribute",
                getHashCodeMethod.Signature.Attributes[0].Type.ToString());
            Assert.AreEqual(
                "global::System.ComponentModel.EditorBrowsableState.Never",
                getHashCodeMethod.Signature.Attributes[0].Arguments[0].ToDisplayString());
        }

        [Test]
        public void ValidateGeneratedIntFixedEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(int));

            var input = InputFactory.Int32Enum("WeatherIconCode", [
                ("Sunny", 1),
                ("MostlySunny", 2),
                ("PartlyCloudy", 3),
            ]);

            var enumType = EnumProvider.Create(input);
            var content = new TypeProviderWriter(enumType).Write().Content;

            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public void ValidateGeneratedLongFixedEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(long));

            var input = InputFactory.Int64Enum("WeatherTimestamp", [
                ("Epoch", 0L),
                ("Y2K", 946684800L),
                ("MaxValue", long.MaxValue),
            ]);

            var enumType = EnumProvider.Create(input);
            var content = new TypeProviderWriter(enumType).Write().Content;

            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public void ValidateGeneratedFloatFixedEnum()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(float));

            var input = InputFactory.Float32Enum("TemperatureScale", [
                ("OneDotOne", 1.1f),
                ("TwoDotTwo", 2.2f),
                ("FourDotFour", 4.4f),
            ]);

            var enumType = EnumProvider.Create(input);
            var content = new TypeProviderWriter(enumType).Write().Content;

            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public void ValidateGeneratedEnumWithLineTerminatorsInDocs()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => typeof(int), includeXmlDocs: true);

            var values = new List<InputEnumTypeValue>();
            var input = InputFactory.Enum("WeatherIconCode", InputPrimitiveType.Int32, values);
            values.Add(new InputEnumTypeValue(
                "Sunny",
                1,
                InputPrimitiveType.Int32,
                "",
                "Line one\rLine two\nLine three\r\nLine four\u0085Line five\u2028Line six\u2029Line seven",
                input));

            var enumType = EnumProvider.Create(input);
            var content = new TypeProviderWriter(enumType).Write().Content;

            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [TestCase("byte")]
        [TestCase("sbyte")]
        [TestCase("short")]
        [TestCase("ushort")]
        [TestCase("int")]
        [TestCase("uint")]
        [TestCase("long")]
        [TestCase("ulong")]
        [TestCase("float")]
        [TestCase("double")]
        [TestCase("string")]
        public void FixedEnumBaseType_OnlyEmittedForAllowedIntegralTypes(string underlyingKeyword)
        {
            var underlying = underlyingKeyword switch
            {
                "byte" => typeof(byte),
                "sbyte" => typeof(sbyte),
                "short" => typeof(short),
                "ushort" => typeof(ushort),
                "int" => typeof(int),
                "uint" => typeof(uint),
                "long" => typeof(long),
                "ulong" => typeof(ulong),
                "float" => typeof(float),
                "double" => typeof(double),
                "string" => typeof(string),
                _ => throw new ArgumentOutOfRangeException(nameof(underlyingKeyword)),
            };

            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (_) => underlying);

            var input = InputFactory.Int32Enum("MockEnum", [("One", 1), ("Two", 2)]);
            var enumType = EnumProvider.Create(input);
            var content = new TypeProviderWriter(enumType).Write().Content;

            Assert.AreEqual(Helpers.GetExpectedFromFile(underlyingKeyword), content);
        }
    }
}
