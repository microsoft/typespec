// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Providers.ModelProviders
{
    public class ModelCustomizationTests
    {
        // Validates that the property body's setter is correctly set based on the property type
        [Test]
        public async Task CanChangeModelName()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);

            AssertCommon(modelTypeProvider, "NewNamespace.Models", "CustomizedModel");
        }

        [Test]
        public async Task CanChangeEnumName()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());


            var inputEnum = InputFactory.StringEnum("mockInputModel", [("value", "value")]);
            var enumProvider = new FixedEnumProvider(inputEnum, null);

            AssertCommon(enumProvider, "NewNamespace.Models", "CustomizedEnum");
        }

        [Test]
        public async Task CanChangePropertyName()
        {
            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] { inputModel },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("Prop2", modelTypeProvider.CustomCodeView.Properties[0].Name);
            var wireInfo = modelTypeProvider.CustomCodeView.Properties[0].WireInfo;
            Assert.IsNotNull(wireInfo);
            Assert.AreEqual("prop1", wireInfo?.SerializedName);

            Assert.AreEqual(0, modelTypeProvider.Properties.Count);

            var fullCtor = modelTypeProvider.Constructors.Last();
            Assert.IsTrue(fullCtor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.AreEqual(2, fullCtor.Signature.Parameters.Count);
        }

        [Test]
        public async Task CanChangePropertyNameAndRedefineOriginal()
        {
            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] { inputModel },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the properties should be added to the custom code view
            Assert.AreEqual(2, modelTypeProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("Prop2", modelTypeProvider.CustomCodeView.Properties[0].Name);
            var wireInfo = modelTypeProvider.CustomCodeView.Properties[0].WireInfo;
            Assert.IsNotNull(wireInfo);
            Assert.AreEqual("prop1", wireInfo!.SerializedName);
            Assert.AreEqual("Prop1", modelTypeProvider.CustomCodeView.Properties[1].Name);
            Assert.IsNull(modelTypeProvider.CustomCodeView.Properties[1].WireInfo);

            // validate canonical view
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);
            Assert.AreEqual("Prop2", modelTypeProvider.CanonicalView.Properties[0].Name);
            wireInfo = modelTypeProvider.CanonicalView.Properties[0].WireInfo;
            Assert.IsNotNull(wireInfo);

            Assert.AreEqual(0, modelTypeProvider.Properties.Count);
        }

        [Test]
        public async Task CustomCodeWinsOverIsExactName()
        {
            // A spec property marked with IsExactName has its exact-cased name preserved.
            // If custom code renames that property via [CodeGenMember], the custom code
            // rename should still win — the generated property is filtered out and the
            // custom property's name is used.
            var props = new[]
            {
                InputFactory.Property("access_token", InputPrimitiveType.String, wireName: "access_token", isExactName: true),
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] { inputModel },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view with its custom name
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("AccessToken", modelTypeProvider.CustomCodeView.Properties[0].Name);

            // serialized name from the spec must be preserved on the custom property
            var wireInfo = modelTypeProvider.CustomCodeView.Properties[0].WireInfo;
            Assert.IsNotNull(wireInfo);
            Assert.AreEqual("access_token", wireInfo!.SerializedName);

            // the generated property should be filtered out
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);

            // canonical view should expose only the custom rename
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);
            Assert.AreEqual("AccessToken", modelTypeProvider.CanonicalView.Properties[0].Name);
        }

        [Test]
        public async Task CustomCodeReplacesDateNormalizedProperty()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("creationDate", dateTime, isRequired: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("Created", modelTypeProvider.CustomCodeView.Properties[0].Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);
            Assert.AreEqual("Created", modelTypeProvider.CanonicalView.Properties[0].Name);
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task CustomCodeReplacesDateNormalizedPropertyUsingRawSpecName()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("creationDate", dateTime, isRequired: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("Created", modelTypeProvider.CustomCodeView.Properties[0].Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);
            Assert.AreEqual("Created", modelTypeProvider.CanonicalView.Properties[0].Name);
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task CustomCodeWithRawDateTimeNameReplacesNormalizedProperty()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("valueDate", dateTime)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            Assert.AreEqual("ValueDate", modelTypeProvider.CustomCodeView!.Properties.Single().Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);
            Assert.AreEqual("ValueDate", modelTypeProvider.CanonicalView!.Properties.Single().Name);
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task CustomCodeWithSpecNameReplacesLastContractPreservedProperty()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("startTime", dateTime, isRequired: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Last"));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // The spec property is generated as the shipped "StartOn" rather than the canonical "StartsOn",
            // so the raw-name customization must suppress "StartOn".
            Assert.AreEqual("StartTime", modelTypeProvider.CustomCodeView!.Properties.Single().Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);

            var canonicalProperty = modelTypeProvider.CanonicalView!.Properties.Single();
            Assert.AreEqual("StartTime", canonicalProperty.Name);
            Assert.AreEqual("startTime", canonicalProperty.WireInfo!.SerializedName);
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task CustomCodeWithLastContractNamePreservesWireInfo()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("startTime", dateTime, isRequired: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Last"));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // The customization uses the name preserved from the last contract, which is neither the raw spec
            // name nor the canonical name. Suppression succeeds trivially because the custom name matches the
            // generated one; what this covers is the reverse lookup, which must still resolve "StartOn" back to
            // the "startTime" spec property so the canonical property keeps its wire information.
            Assert.AreEqual("StartOn", modelTypeProvider.CustomCodeView!.Properties.Single().Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);

            var canonicalProperty = modelTypeProvider.CanonicalView!.Properties.Single();
            Assert.AreEqual("StartOn", canonicalProperty.Name);
            Assert.AreEqual("startTime", canonicalProperty.WireInfo!.SerializedName);
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task CustomCodeRenameWithNameMatchingAnotherSpecPropertyDoesNotSuppressIt()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);

            // Two unrelated spec properties. The customization renames "startTime", and the name it renames to
            // deliberately collides with the identifier form of the *other* spec property, "valueDate".
            // That collision is the point of this test: a custom member's public name must be matched against
            // the spec only when it is a raw-name customization with no explicit CodeGenMember target. Without
            // that distinction the rename also resolves as a customization of "valueDate" and wrongly suppresses
            // its generated property. A non-colliding rename cannot exercise this at all.
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("startTime", dateTime, isRequired: true),
                    InputFactory.Property("valueDate", dateTime, isRequired: true)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // The customization targets only "startTime", so "valueDate" keeps its generated property.
            Assert.AreEqual("ValueDate", modelTypeProvider.CustomCodeView!.Properties.Single().Name);
            Assert.That(modelTypeProvider.Properties.Select(p => p.Name), Is.EqualTo(new[] { "ValueOn" }));

            // Downstream construction and serialization consume the canonical view, which must contain both
            // the renamed custom member and the untouched generated one.
            Assert.That(
                modelTypeProvider.CanonicalView!.Properties.Select(p => p.Name),
                Is.EquivalentTo(new[] { "ValueDate", "ValueOn" }));
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task DuplicateExactIdentifierCustomizationKeepsFirstSpecMatch()
        {
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("start_time", InputPrimitiveType.String, wireName: "firstWireName"),
                    InputFactory.Property("startTime", InputPrimitiveType.String, wireName: "secondWireName")
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            var canonicalProperty = modelTypeProvider.CanonicalView!.Properties.Single();

            // Both spec names collapse to StartTime. Preserve the existing first-wins behavior when resolving
            // that exact identifier rather than incidentally changing it while moving aliases to a later pass.
            Assert.AreEqual("firstWireName", canonicalProperty.WireInfo!.SerializedName);
        }

        [Test]
        public async Task DuplicateExactIdentifierCustomizationSuppressesOnlyFirstSpecMatch()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("start_time", InputPrimitiveType.String, wireName: "firstWireName"),
                    InputFactory.Property("startTime", dateTime, wireName: "secondWireName")
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(DuplicateExactIdentifierCustomizationKeepsFirstSpecMatch)));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // StartTime targets the first exact identifier. It must not resolve to the second property's alias
            // and suppress that property's distinct StartsOn output as well.
            Assert.That(modelTypeProvider.Properties.Select(p => p.Name), Is.EqualTo(new[] { "StartsOn" }));
            Assert.That(
                modelTypeProvider.CanonicalView!.Properties.Select(p => p.WireInfo!.SerializedName),
                Is.EquivalentTo(new[] { "firstWireName", "secondWireName" }));
        }

        [Test]
        public async Task RefilteringPreservesCustomCodeSpecAssociation()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("startTime", dateTime, isRequired: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Last"));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // Mirrors CSharpGen.FilterCustomizedMembers, which re-applies filtering by passing the already
            // filtered members back through Update. The generated property suppressed by the customization is
            // absent from that list, so the spec-name snapshot must survive the second pass.
            modelTypeProvider.Update(
                modelTypeProvider.Methods,
                modelTypeProvider.Constructors,
                modelTypeProvider.Properties,
                modelTypeProvider.Fields);

            Assert.That(
                modelTypeProvider.GeneratedPropertiesBySpecName.Keys,
                Is.EquivalentTo(new[] { "startTime", "StartTime", "StartsOn" }));

            var canonicalProperty = modelTypeProvider.CanonicalView!.Properties.Single();
            Assert.AreEqual("StartOn", canonicalProperty.Name);
            Assert.AreEqual("startTime", canonicalProperty.WireInfo!.SerializedName);
        }

        [Test]
        public async Task RefilteringDoesNotUseStaleAliasToSuppressActiveProperty()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("startTime", dateTime),
                    InputFactory.Property("other", InputPrimitiveType.String)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            var activeProperty = modelTypeProvider.GeneratedPropertiesBySpecName["other"];
            activeProperty.Update(name: "StartsOn");

            // Simulate a visitor removing the customized startTime property and renaming the remaining property
            // before CSharpGen re-applies filtering. The stale startTime -> StartsOn alias must not suppress the
            // active property because its mapped provider is no longer in this filtering pass.
            modelTypeProvider.Update(properties: [activeProperty]);

            Assert.That(modelTypeProvider.Properties.Select(p => p.Name), Is.EqualTo(new[] { "StartsOn" }));
        }

        [Test]
        public async Task HistoricalNameClaimedByCustomRenameIsNotReused()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);

            // The GA contract shipped "StartOn", which "startTime" would normally preserve. Custom code renames
            // the unrelated "foo" onto that same name, so it is no longer available. Preserving it anyway would
            // emit two "StartOn" members, and the collision is resolved by dropping the generated property, which
            // silently loses "startTime" from the output entirely.
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("startTime", dateTime, isRequired: true),
                    InputFactory.Property("foo", InputPrimitiveType.String, isRequired: true)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Last"));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            Assert.AreEqual("StartOn", modelTypeProvider.CustomCodeView!.Properties.Single().Name);

            // "startTime" falls back to the canonical name instead of being dropped.
            Assert.That(modelTypeProvider.Properties.Select(p => p.Name), Is.EqualTo(new[] { "StartsOn" }));
            Assert.That(
                modelTypeProvider.CanonicalView!.Properties.Select(p => p.Name),
                Is.EquivalentTo(new[] { "StartsOn", "StartOn" }));
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task CustomCodeWithCanonicalNameReplacesPreservedProperty()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("startTime", dateTime, isRequired: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Last"));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // The canonical name stays a supported customization target even though the generated property kept
            // the shipped "StartOn", so the generated property must still be replaced.
            Assert.AreEqual("MyStart", modelTypeProvider.CustomCodeView!.Properties.Single().Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);
        }

        [Test]
        public async Task ExactSpecNameTakesPrecedenceOverCanonicalAliasForCustomization()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("startTime", dateTime, wireName: "startTime", isRequired: true),
                    InputFactory.Property("startsOn", dateTime, wireName: "startsOn", isRequired: true)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Last"));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // The raw StartsOn customization targets the exact "startsOn" spec property. It must not resolve
            // through the earlier startTime property's canonical StartsOn alias and suppress the preserved StartOn.
            Assert.That(modelTypeProvider.Properties.Select(p => p.Name), Is.EqualTo(new[] { "StartOn" }));

            var canonicalProperties = modelTypeProvider.CanonicalView!.Properties.ToDictionary(p => p.Name);
            Assert.That(canonicalProperties.Keys, Is.EquivalentTo(new[] { "StartOn", "StartsOn" }));
            Assert.AreEqual("startTime", canonicalProperties["StartOn"].WireInfo!.SerializedName);
            Assert.AreEqual("startsOn", canonicalProperties["StartsOn"].WireInfo!.SerializedName);
        }

        [Test]
        public async Task ExactNameSpecPropertyTakesPrecedenceOverCanonicalAliasForCustomization()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("startTime", dateTime, wireName: "startTime", isRequired: true),
                    InputFactory.Property("StartsOn", dateTime, wireName: "startsOn", isRequired: true, isExactName: true)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(ExactSpecNameTakesPrecedenceOverCanonicalAliasForCustomization)),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    "Last",
                    method: nameof(ExactSpecNameTakesPrecedenceOverCanonicalAliasForCustomization)));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            Assert.That(modelTypeProvider.Properties.Select(p => p.Name), Is.EqualTo(new[] { "StartOn" }));

            var canonicalProperties = modelTypeProvider.CanonicalView!.Properties.ToDictionary(p => p.Name);
            Assert.That(canonicalProperties.Keys, Is.EquivalentTo(new[] { "StartOn", "StartsOn" }));
            Assert.AreEqual("startTime", canonicalProperties["StartOn"].WireInfo!.SerializedName);
            Assert.AreEqual("startsOn", canonicalProperties["StartsOn"].WireInfo!.SerializedName);
        }

        [Test]
        public async Task HistoricalNameClaimedByRenamedCustomFieldIsNotReused()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property("startTime", dateTime, isRequired: true),
                    InputFactory.Property("foo", InputPrimitiveType.String, isRequired: true)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Last"));

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // A custom field renamed onto the shipped name claims it just as a custom property would, because
            // customization filtering treats custom fields as claims on property names.
            Assert.AreEqual("StartOn", modelTypeProvider.CustomCodeView!.Fields.Single().Name);
            Assert.That(modelTypeProvider.Properties.Select(p => p.Name), Is.EqualTo(new[] { "StartsOn" }));
        }

        [Test]
        public async Task CustomCodeReplacesAcronymNormalizedProperty()
        {
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("ipFoo", InputPrimitiveType.String, isRequired: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("Foo", modelTypeProvider.CustomCodeView.Properties[0].Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);
            Assert.AreEqual("Foo", modelTypeProvider.CanonicalView.Properties[0].Name);
            Assert.IsTrue(modelTypeProvider.CanonicalView.Properties[0].WireInfo!.IsRequired);
            Assert.IsFalse(modelTypeProvider.CanonicalView.Properties[0].WireInfo!.IsReadOnly);
            Assert.IsTrue(modelTypeProvider.CanonicalView.Properties[0].Body.HasSetter);
            CollectionAssert.AreEqual(
                new[] { "foo" },
                modelTypeProvider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public).Signature.Parameters.Select(p => p.Name));
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task LegacyAcronymCustomizationRetainsInputIdentity(
            [Values("Renamed", "InPlace", "Handwritten")] string style, [Values] bool lastContract)
        {
            var inputProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, isRequired: true);
            var input = InputFactory.Model("mockInputModel", properties: [inputProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync($"Current,{style}"),
                lastContractCompilation: lastContract
                    ? () => Helpers.GetCompilationFromDirectoryAsync($"Last,{(style == "Renamed" ? "Renamed" : "InPlace")}") : null,
                additionalMetadataReferences: [MetadataReference.CreateFromFile(typeof(BinaryData).Assembly.Location)]);
            var model = generator.Object.OutputLibrary.TypeProviders.Single(provider => provider.Name == "MockInputModel");
            Assert.IsEmpty(model.Properties);
            var property = model.CanonicalView?.Properties.Single() ?? throw new AssertionException("Missing canonical property.");
            Assert.AreEqual(style == "Renamed" ? "Address" : "PublicIPHTTPAddress", property.Name);
            Assert.AreSame(inputProperty, property.InputProperty);
            Assert.AreEqual("publicIpHTTPAddress", property.WireInfo?.SerializedName);
            Assert.AreEqual(style == "Renamed" ? "String" : "BinaryData", property.Type.Name);
            Assert.AreEqual("System", property.Type.Namespace);
        }

        [Test]
        public async Task LegacyAcronymAliasDoesNotReplaceExactSibling()
        {
            var inputProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String);
            var owner = InputFactory.Property("PublicIPHTTPAddress", InputPrimitiveType.String,
                isExactName: true, wireName: "owner-wire");
            var input = InputFactory.Model("mockInputModel", properties: [inputProperty, owner]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync("Current,Renamed",
                    method: nameof(LegacyAcronymCustomizationRetainsInputIdentity)));
            var model = generator.Object.OutputLibrary.TypeProviders.Single(provider => provider.Name == "MockInputModel");
            Assert.AreSame(inputProperty, model.Properties.Single().InputProperty);
            var property = model.CanonicalView?.Properties.Single(property => property.Name == "Address")
                ?? throw new AssertionException("Missing custom property.");
            Assert.AreSame(owner, property.InputProperty);
            Assert.AreEqual("owner-wire", property.WireInfo?.SerializedName);
        }

        [Test]
        public async Task LegacyAcronymCustomizationMapsExternalBaseProperty()
        {
            var inputProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String);
            var external = InputFactory.Model("ExternalPayload", properties: [inputProperty],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var input = InputFactory.Model("mockInputModel", baseModel: external);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync("Current,Renamed",
                    method: nameof(LegacyAcronymCustomizationRetainsInputIdentity)));
            var model = generator.Object.OutputLibrary.TypeProviders.Single(provider => provider.Name == "MockInputModel");
            var property = model.CanonicalView?.Properties.Single(property => property.Name == "Address")
                ?? throw new AssertionException("Missing external replacement.");
            Assert.AreSame(inputProperty, property.InputProperty);
            Assert.AreEqual("publicIpHTTPAddress", property.WireInfo?.SerializedName);
        }

        [Test]
        public async Task InPlaceHistoricalDateCustomizationRetainsWireIdentity(
            [Values("HTTPStartTime", "SASExpirationTime")] string inputName)
        {
            var dateTime = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339,
                "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var inputProperty = InputFactory.Property(inputName, dateTime, isRequired: true, wireName: "wire-time");
            var input = InputFactory.Model("mockInputModel", properties: [inputProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync("Current"),
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync("Last"));
            var model = generator.Object.OutputLibrary.TypeProviders.Single(provider => provider.Name == "MockInputModel");
            Assert.IsEmpty(model.Properties);
            var name = inputName == "HTTPStartTime" ? "HTTPStartOn" : "SASExpirationOn";
            var property = model.CanonicalView?.Properties.Single(property => property.Name == name)
                ?? throw new AssertionException("Missing historical customization.");
            Assert.AreSame(inputProperty, property.InputProperty);
            Assert.AreEqual("wire-time", property.WireInfo?.SerializedName);
        }

        [Test]
        public async Task RenamedPropertyIdentityDoesNotBindAliasShim([Values("Raw", "Legacy", "Field")] string style)
        {
            var inputProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String);
            var input = InputFactory.Model("mockInputModel", properties: [inputProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(style));
            var model = generator.Object.OutputLibrary.TypeProviders.Single(provider => provider.Name == "MockInputModel");
            Assert.IsEmpty(model.Properties);
            var canonical = model.CanonicalView ?? throw new AssertionException("Missing canonical view.");
            var canonicalProperties = canonical.Properties;
            var shimName = style == "Legacy" ? "PublicIPHttpAddress" : "PublicIPHTTPAddress";
            var shim = model.CustomCodeView?.Properties.Single(property => property.Name == shimName)
                ?? throw new AssertionException("Missing custom shim.");
            Assert.IsNull(shim.WireInfo);
            Assert.IsNull(shim.InputProperty);
            if (style == "Field")
            {
                Assert.AreEqual("publicIpHTTPAddress", canonical.Fields.Single(field => field.Name == "_address").WireInfo?.SerializedName);
            }
            else
            {
                var property = canonicalProperties.Single(property => property.Name == "Address");
                Assert.AreSame(inputProperty, property.InputProperty);
                Assert.AreEqual("publicIpHTTPAddress", property.WireInfo?.SerializedName);
            }
        }

        [Test]
        public async Task ExternalExactNameDoesNotSuppressLocalLegacyAlias()
        {
            var externalProperty = InputFactory.Property("PublicIPHTTPAddress", InputPrimitiveType.String,
                isExactName: true, wireName: "ext");
            var external = InputFactory.Model("ExternalPayload", properties: [externalProperty],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var localProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: external, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var model = generator.Object.OutputLibrary.TypeProviders.Single(provider => provider.Name == "MockInputModel");
            var generated = model.Properties.Single();
            Assert.AreEqual("PublicIPHttpAddress", generated.Name);
            Assert.AreSame(localProperty, generated.InputProperty);
            Assert.AreEqual("loc", generated.WireInfo?.SerializedName);
            var replacement = model.CanonicalView?.Properties.Single(property => property.Name == "Addr")
                ?? throw new AssertionException("Missing external replacement.");
            Assert.AreSame(externalProperty, replacement.InputProperty);
            Assert.AreEqual("ext", replacement.WireInfo?.SerializedName);
        }

        [Test]
        public async Task FieldsFirstAccessUsesPreservedSpecNames([Values] bool renamedProperty)
        {
            var dateTime = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339,
                "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var inputProperty = InputFactory.Property("HTTPStartTime", dateTime, wireName: "HTTPStartTime");
            var input = InputFactory.Model("mockInputModel", properties: [inputProperty]);
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(renamedProperty ? "Property" : "Field"),
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync("Last"));
            var model = new ModelProvider(input);
            var canonical = model.CanonicalView ?? throw new AssertionException("Missing canonical view.");
            var field = canonical.Fields.Single(field => field.Name == (renamedProperty ? "HTTPStartTime" : "_startOn"));
            if (renamedProperty)
            {
                Assert.IsNull(field.WireInfo);
                var property = canonical.Properties.Single(property => property.Name == "Start");
                Assert.AreSame(inputProperty, property.InputProperty);
                Assert.AreEqual("HTTPStartTime", property.WireInfo?.SerializedName);
            }
            else
            {
                Assert.AreEqual("HTTPStartTime", field.WireInfo?.SerializedName);
            }
        }

        [Test]
        public async Task FieldsFirstAccessUsesEmittedCollisionName()
        {
            var input = InputFactory.Model("Foo", properties: [InputFactory.Property("Foo", InputPrimitiveType.String, wireName: "Foo")]);
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var canonical = new ModelProvider(input).CanonicalView ?? throw new AssertionException("Missing canonical view.");
            Assert.AreEqual("Foo", canonical.Fields.Single(field => field.Name == "_value").WireInfo?.SerializedName);
        }

        [Test]
        public async Task CanonicalResetClearsUnmappedCustomWireInfo([Values] bool discriminator)
        {
            var value = InputFactory.Property("value", InputPrimitiveType.String, isDiscriminator: discriminator);
            var input = InputFactory.Model("mockInputModel", properties:
                [value, InputFactory.Property("valueField", InputPrimitiveType.String)], discriminatorProperty: discriminator ? value : null);
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var model = new ModelProvider(input);
            var canonical = model.CanonicalView ?? throw new AssertionException("Missing canonical view.");
            var field = canonical.Fields.Single(field => field.Name == "ValueField");
            var property = canonical.Properties.Single(property => property.Name == "Value");
            Assert.AreEqual("valueField", field.WireInfo?.SerializedName);
            Assert.AreEqual("value", property.WireInfo?.SerializedName);
            Assert.AreEqual(discriminator, property.IsDiscriminator);
            field.Update(name: "UnmappedField");
            property.Update(name: "UnmappedValue");
            model.Update();
            var updated = model.CanonicalView ?? throw new AssertionException("Missing updated canonical view.");
            Assert.IsNull(updated.Fields.Single(field => field.Name == "UnmappedField").WireInfo);
            var unmapped = updated.Properties.Single(property => property.Name == "UnmappedValue");
            Assert.IsNull(unmapped.WireInfo);
            Assert.IsNull(unmapped.InputProperty);
            Assert.IsFalse(unmapped.IsDiscriminator);
        }

        [Test]
        public async Task CanonicalExternalExactNameDoesNotBindLocalAlias([Values] bool fieldCustomization)
        {
            var externalProperty = InputFactory.Property("PublicIPHTTPAddress", InputPrimitiveType.String,
                isExactName: true, wireName: "ext");
            var external = InputFactory.Model("ExternalPayload", properties: [externalProperty],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var localProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: external, properties: [localProperty]);
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(fieldCustomization ? "Field" : "Property"));
            var model = new ModelProvider(input);
            var canonical = model.CanonicalView ?? throw new AssertionException("Missing canonical view.");
            var local = canonical.Properties.Single(property => property.Name == "PublicIPHttpAddress");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            if (fieldCustomization)
            {
                Assert.IsNull(canonical.Fields.Single(field => field.Name == "_ext").WireInfo);
            }
            else
            {
                var custom = canonical.Properties.Single(property => property.Name == "PublicIPHTTPAddress");
                Assert.IsNull(custom.InputProperty);
                Assert.IsNull(custom.WireInfo);
            }
        }

        [TestCase("Bare")]
        [TestCase("Renamed")]
        [TestCase("Handwritten")]
        public async Task EffectiveExternalPropertiesKeepLocalWireIdentity(string style)
        {
            var externalProperty = InputFactory.Property(style == "Renamed" ? "rawAddr" : "publicIpHTTPAddress",
                InputPrimitiveType.String, wireName: "ext");
            var external = InputFactory.Model("ExternalPayload", properties: style == "Handwritten" ? [] : [externalProperty],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var localProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: external, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(style));
            generator.Object.AddVisitor(new CustomizedExternalModelVisitor(external));
            var baseProvider = generator.Object.TypeFactory.CreateModel(external)
                ?? throw new AssertionException("Missing external provider.");
            Assert.IsEmpty(baseProvider.Properties);
            Assert.AreEqual(1, baseProvider.CanonicalView?.Properties.Count);
            var model = generator.Object.TypeFactory.CreateModel(input) ?? throw new AssertionException("Missing derived model.");
            var canonical = model.CanonicalView ?? throw new AssertionException("Missing canonical view.");
            var local = canonical.Properties.Single(property => property.Name == "PublicIPHttpAddress");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            var custom = canonical.Properties.Single(property => property.Name == (style == "Renamed" ? "DerivedExtAddr" : "PublicIPHTTPAddress"));
            if (style == "Renamed")
            {
                Assert.AreSame(externalProperty, custom.InputProperty);
                Assert.AreEqual("ext", custom.WireInfo?.SerializedName);
            }
            else
            {
                Assert.IsNull(custom.InputProperty);
                Assert.IsNull(custom.WireInfo);
            }
        }

        [Test]
        public async Task ExternalRedefineOriginalShimRetainsStrongName()
        {
            var external = InputFactory.Model("ExternalPayload", properties:
                [InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "ext")],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var input = InputFactory.Model("mockInputModel", baseModel: external);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync("Shim",
                    method: nameof(EffectiveExternalPropertiesKeepLocalWireIdentity)));
            generator.Object.AddVisitor(new CustomizedExternalModelVisitor(external));
            var provider = generator.Object.TypeFactory.CreateModel(external)
                ?? throw new AssertionException("Missing external provider.");
            Assert.IsEmpty(provider.Properties);
            CollectionAssert.AreEqual(new[] { "Address" }, provider.CanonicalView.Properties.Select(property => property.Name));
            Assert.IsTrue(TypeProvider.GetExternalBaseExactPropertyNames(input).Contains("PublicIPHTTPAddress"));
        }

        [TestCase("ShimDerived")]
        [TestCase("ShimNoCustom")]
        [TestCase("ShimFieldNoCustom")]
        [TestCase("CanonicalEmitted")]
        public async Task RoundSixExternalReplacementPrecedence(string style)
        {
            var externalProperty = InputFactory.Property(style == "CanonicalEmitted" ? "rawAddr" : "publicIpHTTPAddress",
                InputPrimitiveType.String, wireName: "ext");
            var external = InputFactory.Model("ExternalPayload", properties: [externalProperty],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var localProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: external, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(style));
            generator.Object.AddVisitor(new CustomizedExternalModelVisitor(external));
            var model = generator.Object.TypeFactory.CreateModel(input) ?? throw new AssertionException("Missing derived model.");
            Assert.AreSame(localProperty, model.Properties.Single().InputProperty);
            var local = model.CanonicalView.Properties.Single(property => property.Name == "PublicIPHttpAddress");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            if (style is "ShimDerived" or "CanonicalEmitted")
            {
                var custom = model.CanonicalView.Properties.Single(property => property.Name == "DerivedExtAddr");
                Assert.AreSame(externalProperty, custom.InputProperty);
                Assert.AreEqual("ext", custom.WireInfo?.SerializedName);
            }
        }

        [Test]
        public async Task RoundSixExternalStrongNamesCrossLocalIntermediate()
        {
            var external = InputFactory.Model("ExternalPayload",
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var middle = InputFactory.Model("LocalMid", baseModel: external);
            var localProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: middle, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, middle, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync("Handwritten",
                    method: nameof(EffectiveExternalPropertiesKeepLocalWireIdentity)));
            generator.Object.AddVisitor(new CustomizedExternalModelVisitor(external));
            var canonical = generator.Object.TypeFactory.CreateModel(input)?.CanonicalView
                ?? throw new AssertionException("Missing derived model.");
            var local = canonical.Properties.Single(property => property.Name == "PublicIPHttpAddress");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            Assert.IsNull(canonical.Properties.Single(property => property.Name == "PublicIPHTTPAddress").WireInfo);
        }

        [Test]
        public async Task RoundSixCompiledExternalStrongNamesRemainReserved()
        {
            var identity = typeof(LegacyAcronymFrameworkBase).AssemblyQualifiedName
                ?? throw new AssertionException("Missing compiled framework identity.");
            var external = InputFactory.Model("ExternalPayload",
                external: new InputExternalTypeMetadata(identity, null, null));
            var localProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: external, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync("Property",
                    method: nameof(CanonicalExternalExactNameDoesNotBindLocalAlias)));
            var model = generator.Object.TypeFactory.CreateModel(input) ?? throw new AssertionException("Missing derived model.");
            Assert.IsInstanceOf<SystemObjectModelProvider>(model.BaseModelProvider);
            var local = model.CanonicalView.Properties.Single(property => property.Name == "PublicIPHttpAddress");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            Assert.IsNull(model.CanonicalView.Properties.Single(property => property.Name == "PublicIPHTTPAddress").WireInfo);
        }

        [Test]
        public async Task RoundSevenCompiledExternalNameDoesNotRebindLocalEmission()
        {
            var identity = typeof(CompiledHttpMethodBase).AssemblyQualifiedName
                ?? throw new AssertionException("Missing compiled framework identity.");
            var external = InputFactory.Model("ExternalPayload", properties: [], external: new InputExternalTypeMetadata(identity, null, null));
            var localProperty = InputFactory.Property("HTTPMethod", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: external, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var model = generator.Object.TypeFactory.CreateModel(input) ?? throw new AssertionException("Missing derived model.");
            var local = model.CanonicalView.Properties.Single(property => property.Name == "HttpMethod");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            var custom = model.CanonicalView.Properties.Single(property => property.Name == "CustomMethod");
            Assert.IsNull(custom.WireInfo);
            Assert.IsNull(custom.InputProperty);
        }

        [Test]
        public async Task RoundSevenPreservedLocalNameDoesNotRebindExternalAlias()
        {
            var externalProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "ext");
            var external = InputFactory.Model("ExternalPayload", properties: [externalProperty],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var localProperty = InputFactory.Property("publicIpHTTPAddress", InputPrimitiveType.String, wireName: "loc");
            var input = InputFactory.Model("mockInputModel", baseModel: external, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync("ShimDerived",
                    method: nameof(RoundSixExternalReplacementPrecedence)),
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync());
            generator.Object.AddVisitor(new CustomizedExternalModelVisitor(external));
            var model = generator.Object.TypeFactory.CreateModel(input) ?? throw new AssertionException("Missing derived model.");
            var local = model.CanonicalView.Properties.Single(property => property.Name == "PublicIPHTTPAddress");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            var custom = model.CanonicalView.Properties.Single(property => property.Name == "DerivedExtAddr");
            Assert.AreSame(externalProperty, custom.InputProperty);
            Assert.AreEqual("ext", custom.WireInfo?.SerializedName);
        }

        [Test]
        public async Task RoundSevenExactOnlyLocalPropertyRetainsLazyExternalExclusion()
        {
            var externalProperty = InputFactory.Property("rawFoo", InputPrimitiveType.String, wireName: "ext");
            var external = InputFactory.Model("ExternalPayload", properties: [externalProperty],
                external: new InputExternalTypeMetadata("System.Object", null, null));
            var localProperty = InputFactory.Property("Foo", InputPrimitiveType.String, isExactName: true, wireName: "loc");
            var input = InputFactory.Model("Foo", baseModel: external, properties: [localProperty]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [external, input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            generator.Object.AddVisitor(new CustomizedExternalModelVisitor(external));
            var model = generator.Object.TypeFactory.CreateModel(input) ?? throw new AssertionException("Missing derived model.");
            Assert.AreSame(localProperty, model.Properties.Single().InputProperty);
            var local = model.CanonicalView.Properties.Single(property => property.Name == "FooProperty");
            Assert.AreSame(localProperty, local.InputProperty);
            Assert.AreEqual("loc", local.WireInfo?.SerializedName);
            var custom = model.CanonicalView.Properties.Single(property => property.Name == "DerivedExtFoo");
            Assert.AreSame(externalProperty, custom.InputProperty);
            Assert.AreEqual("ext", custom.WireInfo?.SerializedName);
        }

        private sealed class CustomizedExternalModelVisitor(InputModelType external) : LibraryVisitor
        {
            protected internal override ModelProvider? PreVisitModel(InputModelType model, ModelProvider? type)
                => ReferenceEquals(model, external) ? new ModelProvider(model) : type;
        }

        [Test]
        public async Task EmittedCollisionCustomizationRetainsHistoricalWire()
        {
            var dateTime = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339,
                "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var inputProperty = InputFactory.Property("HTTPStartTime", dateTime, wireName: "HTTPStartTime");
            var input = InputFactory.Model("HTTPStartOn", properties: [inputProperty]);
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync("Last"));
            var model = new ModelProvider(input);
            Assert.IsEmpty(model.Properties);
            var property = model.CanonicalView?.Properties.Single(property => property.Name == "HttpStartOnProperty")
                ?? throw new AssertionException("Missing emitted-name customization.");
            Assert.AreSame(inputProperty, property.InputProperty);
            Assert.AreEqual("HTTPStartTime", property.WireInfo?.SerializedName);
        }

        [Test]
        public async Task ExactNameCodeGenMemberReplacesProperty()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("CreatedFoo", dateTime, isRequired: true, isExactName: true)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("Created", modelTypeProvider.CustomCodeView.Properties[0].Name);
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);
            Assert.AreEqual("Created", modelTypeProvider.CanonicalView.Properties[0].Name);
            Assert.AreEqual($"{Helpers.GetExpectedFromFile("Expected")}\n", new TypeProviderWriter(modelTypeProvider).Write().Content);
        }

        [Test]
        public async Task CustomCodeWinsOverIsExactNameOnModel()
        {
            // A spec model marked with IsExactName has its exact-cased name preserved.
            // If custom code renames that model via [CodeGenType], the custom code rename
            // should still win.
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("snake_case_model", properties: props, isExactName: true);
            var modelTypeProvider = new ModelProvider(inputModel);

            AssertCommon(modelTypeProvider, "NewNamespace.Models", "CustomizedModel");
        }

        [Test]
        public async Task CustomCodeWinsOverIsExactNameOnEnum()
        {
            // A spec enum marked with IsExactName has its exact-cased name preserved.
            // If custom code renames that enum via [CodeGenType], the custom code rename
            // should still win.
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var inputEnum = InputFactory.StringEnum("snake_case_enum", [("value", "value")], isExactName: true);
            var enumProvider = new FixedEnumProvider(inputEnum, null);

            AssertCommon(enumProvider, "NewNamespace.Models", "CustomizedEnum");
        }

        [Test]
        public async Task CustomCodeWinsOverAcronymNormalizationOnModel()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var inputModel = InputFactory.Model("IpAddress");
            var modelProvider = new ModelProvider(inputModel);

            AssertCommon(modelProvider, "NewNamespace.Models", "CustomizedModel");
        }

        [Test]
        public async Task CustomCodeWinsOverAcronymNormalizationOnEnum()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var inputEnum = InputFactory.StringEnum("IpKind", [("value", "value")]);
            var enumProvider = new FixedEnumProvider(inputEnum, null);

            AssertCommon(enumProvider, "NewNamespace.Models", "CustomizedEnum");
        }

        [Test]
        public async Task CanChangePropertyType()
        {
            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] { inputModel },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the property type should be changed
            Assert.AreEqual(new CSharpType(typeof(int[])), modelTypeProvider.CustomCodeView.Properties[0].Type);
        }

        [Test]
        public async Task CanChangePropertyTypeToEnum()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputPrimitiveType.String)
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the property type should be changed
            Assert.AreEqual("SomeEnum", modelTypeProvider.CustomCodeView.Properties[0].Type.Name);
            Assert.IsTrue(modelTypeProvider.CustomCodeView.Properties[0].Type.IsNullable);
        }

        [Test]
        public async Task CanChangeListOfEnumPropToListOfExtensibleEnumField()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Array(InputFactory.StringEnum(
                    "MyEnum",
                    [("foo", "bar")],
                    usage: InputModelTypeUsage.Input)))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the field should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Fields.Count);
            // the canonical type should be changed
            Assert.AreEqual(2, modelTypeProvider.CanonicalView!.Fields.Count);

            var enumCollectionProp = modelTypeProvider.CanonicalView.Fields.Where(f => f.Name == "_prop1").FirstOrDefault();
            Assert.IsNotNull(enumCollectionProp);
            Assert.IsFalse(enumCollectionProp!.Type.IsNullable);
            Assert.IsTrue(enumCollectionProp.Type.IsList);

            var elementType = enumCollectionProp.Type.ElementType;
            Assert.AreEqual("MyEnum", elementType.Name);
            Assert.IsFalse(elementType.IsNullable);
            Assert.IsTrue(elementType.IsEnum);
            Assert.IsTrue(elementType.IsStruct);
        }

        [Test]
        public async Task CanChangeListOfEnumPropToListOfExtensibleEnum()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Array(InputFactory.StringEnum(
                    "MyEnum",
                    [("foo", "bar")],
                    usage: InputModelTypeUsage.Input)))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var enumCollectionProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", enumCollectionProp.Name);
            Assert.IsFalse(enumCollectionProp.Type.IsNullable);
            Assert.IsTrue(enumCollectionProp.Type.IsList);

            var elementType = enumCollectionProp.Type.ElementType;
            Assert.AreEqual("MyEnum", elementType.Name);
            Assert.IsFalse(elementType.IsNullable);
            Assert.IsTrue(elementType.IsEnum);
            Assert.IsTrue(elementType.IsStruct);
        }

        [Test]
        public async Task CanChangeDictOfEnumPropToDictOfExtensibleEnum()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Dictionary(InputFactory.StringEnum(
                    "MyEnum",
                    [("foo", "bar")],
                    usage: InputModelTypeUsage.Input)))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var enumCollectionProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", enumCollectionProp.Name);
            Assert.IsFalse(enumCollectionProp.Type.IsNullable);
            Assert.IsTrue(enumCollectionProp.Type.IsDictionary);

            var elementType = enumCollectionProp.Type.ElementType;
            Assert.AreEqual("MyEnum", elementType.Name);
            Assert.IsFalse(elementType.IsNullable);
            Assert.IsTrue(elementType.IsEnum);
            Assert.IsTrue(elementType.IsStruct);
        }

        [Test]
        public async Task CanChangeListOfModelToReadOnlyListOfModel()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Array(InputFactory.Model(
                    "Foo",
                    usage: InputModelTypeUsage.Input)))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var listProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", listProp.Name);
            Assert.IsFalse(listProp.Type.IsNullable);
            Assert.IsTrue(listProp.Type.IsList);

            var elementType = listProp.Type.ElementType;
            Assert.AreEqual("global::Sample.Models.Foo", elementType.ToString());
            Assert.AreEqual("Sample.Models", elementType.Namespace);
            Assert.IsFalse(elementType.IsNullable);
        }

        [Test]
        public async Task CanChangeListOfEnumToReadOnlyListOfEnum()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Array(InputFactory.StringEnum(
                    "Foo",
                    [("foo", "bar")],
                    usage: InputModelTypeUsage.Input)))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var listProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", listProp.Name);
            Assert.IsFalse(listProp.Type.IsNullable);
            Assert.IsTrue(listProp.Type.IsList);

            var elementType = listProp.Type.ElementType;
            Assert.AreEqual("global::Sample.Models.Foo", elementType.ToString());
            Assert.AreEqual("Sample.Models", elementType.Namespace);
            Assert.IsFalse(elementType.IsNullable);
            Assert.IsFalse(elementType.IsStruct);
            Assert.IsFalse(elementType.IsLiteral);
        }

        [Test]
        public async Task CanChangeListOfExtensibleEnumToReadOnlyListOfExtensibleEnum()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Array(InputFactory.StringEnum(
                    "MyEnum",
                    [("foo", "bar")],
                    isExtensible: true,
                    usage: InputModelTypeUsage.Input)))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var listProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", listProp.Name);
            Assert.IsFalse(listProp.Type.IsNullable);
            Assert.IsTrue(listProp.Type.IsList);

            var elementType = listProp.Type.ElementType;
            Assert.AreEqual("global::Sample.Models.Foo", elementType.ToString());
            Assert.AreEqual("Sample.Models", elementType.Namespace);
            Assert.IsFalse(elementType.IsNullable);
            Assert.IsTrue(elementType.IsStruct);
            Assert.IsFalse(elementType.IsLiteral);
        }

        [Test]
        public async Task CanChangeDictionaryOfModelToReadOnlyDictionaryOfModel()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Dictionary(InputFactory.Model(
                    "Foo",
                    usage: InputModelTypeUsage.Input)))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var listProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", listProp.Name);
            Assert.IsFalse(listProp.Type.IsNullable);
            Assert.IsTrue(listProp.Type.IsDictionary);

            var elementType = listProp.Type.ElementType;
            Assert.AreEqual("global::Sample.Models.Foo", elementType.ToString());
            Assert.AreEqual("Sample.Models", elementType.Namespace);
            Assert.IsFalse(elementType.IsNullable);
        }

        [Test]
        public async Task CanChangeModelProperty()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Model(
                    "Foo",
                    usage: InputModelTypeUsage.Input),
                    isRequired: true)
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var modelProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", modelProp.Name);
            Assert.IsFalse(modelProp.Type.IsNullable);
            Assert.IsFalse(modelProp.Body.HasSetter);
            Assert.AreEqual("global::Sample.Models.Foo", modelProp.Type.ToString());
            Assert.AreEqual("Sample.Models", modelProp.Type.Namespace);
        }

        [Test]
        public async Task CanChangeModelPropertyWithChangedNamespace()
        {
            var propertyModel = InputFactory.Model(
                "Foo",
                usage: InputModelTypeUsage.Input);
            var props = new[]
            {
                InputFactory.Property("Prop1", propertyModel)
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [propertyModel, inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            var propertyModelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "Foo");
            // simulate a visitor that changes the model's namespace
            propertyModelProvider.Update(@namespace: "Updated.Namespace.Models");
            modelTypeProvider.Reset();

            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView.Properties.Count);

            var modelProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", modelProp.Name);
            Assert.IsFalse(modelProp.Type.IsNullable);
            Assert.IsFalse(modelProp.Body.HasSetter);
            Assert.AreEqual("global::Updated.Namespace.Models.Foo", modelProp.Type.ToString());
            Assert.AreEqual("Updated.Namespace.Models", modelProp.Type.Namespace);
        }

        [Test]
        public async Task CanChangeModelPropertyWhenModelIsCustomized()
        {
            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Model(
                    "Foo",
                    usage: InputModelTypeUsage.Input))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var modelProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", modelProp.Name);
            Assert.IsFalse(modelProp.Type.IsNullable);
            Assert.IsFalse(modelProp.Body.HasSetter);
            Assert.AreEqual("global::Sample.Models.Custom.Foo", modelProp.Type.ToString());
            Assert.AreEqual("Sample.Models.Custom", modelProp.Type.Namespace);
        }

        [Test]
        public async Task CanChangePropertyAccessibility()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] {
                    InputFactory.Model("mockInputModel", properties: new[] {
                        InputFactory.Property("prop1", InputPrimitiveType.String)
                    })
                },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();
            await csharpGen.ExecuteAsync();
            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the property accessibility should be changed
            Assert.IsTrue(modelTypeProvider.CustomCodeView.Properties[0].Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            // the wire info should be stored on the custom property
            Assert.IsNotNull(modelTypeProvider.CustomCodeView.Properties[0].WireInfo);

            var fullCtor = modelTypeProvider.Constructors.Last();
            Assert.IsTrue(fullCtor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.AreEqual(2, fullCtor.Signature.Parameters.Count);
        }

        private static void AssertCommon(TypeProvider typeProvider, string expectedNamespace, string expectedName)
        {
            Assert.IsNotNull(typeProvider.CustomCodeView);
            Assert.AreEqual(expectedNamespace, typeProvider.Type.Namespace);
            Assert.AreEqual(expectedName, typeProvider.Type.Name);
            Assert.AreEqual(typeProvider.CustomCodeView?.Name, typeProvider.Type.Name);
            Assert.AreEqual(typeProvider.CustomCodeView?.Type.Namespace, typeProvider.Type.Namespace);
        }

        [TestCase]
        public async Task CanChangeToStruct()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);

            Assert.IsTrue(modelTypeProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public | TypeSignatureModifiers.Partial | TypeSignatureModifiers.ReadOnly | TypeSignatureModifiers.Struct));
            Assert.IsTrue(modelTypeProvider.Type.IsValueType);
        }

        [Test]
        public async Task CanChangeModelNameAndToStructAtSameTime()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);

            Assert.IsTrue(modelTypeProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public | TypeSignatureModifiers.Partial | TypeSignatureModifiers.ReadOnly | TypeSignatureModifiers.Struct));
            Assert.IsTrue(modelTypeProvider.Type.IsValueType);
            Assert.AreEqual("CustomizedModel", modelTypeProvider.Type.Name);
            Assert.AreEqual("NewNamespace.Models", modelTypeProvider.Type.Namespace);
        }

        [Test]
        public async Task CanChangeAccessibility()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[] {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);

            Assert.IsTrue(modelTypeProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Internal | TypeSignatureModifiers.Partial | TypeSignatureModifiers.Class));
            Assert.IsFalse(modelTypeProvider.Type.IsPublic);
        }

        [Test]
        public async Task CanChangeEnumToExtensibleEnum()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Updated to use Int32Enum with collection expression for values
            var inputEnum = InputFactory.Int32Enum(
                "mockInputModel",
                [("val1", 1), ("val2", 2), ("val3", 3)],
                isExtensible: false
            );
            var enumProvider = CodeModelGenerator.Instance.TypeFactory.CreateEnum(inputEnum);

            Assert.IsNotNull(enumProvider);
            Assert.IsTrue(enumProvider is ExtensibleEnumProvider);
            Assert.IsTrue(enumProvider!.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public | TypeSignatureModifiers.Partial | TypeSignatureModifiers.Struct | TypeSignatureModifiers.ReadOnly));
        }

        [Test]
        public async Task CanChangeEnumNullableTypeModelProperty()
        {
            var inputEnum = InputFactory.Int32Enum(
               "Foo",
               [("val1", 1), ("val2", 2), ("val3", 3)],
               isExtensible: false
           );
            var props = new[]
            {
                InputFactory.Property("Prop1", inputEnum),
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var modelProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", modelProp.Name);
            Assert.IsFalse(modelProp.Type.IsNullable);
            Assert.IsFalse(modelProp.Body.HasSetter);
            Assert.AreEqual("global::Sample.Models.Foo", modelProp.Type.ToString());
            Assert.AreEqual("Sample.Models", modelProp.Type.Namespace);
        }

        [Test]
        public async Task CanChangeEnumTypeModelPropertyToNullable()
        {
            var inputEnum = InputFactory.Int32Enum(
               "Foo",
               [("val1", 1), ("val2", 2), ("val3", 3)],
               isExtensible: false
           );
            var props = new[]
            {
                InputFactory.Property("Prop1", inputEnum),
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the property should be added to the custom code view
            Assert.AreEqual(1, modelTypeProvider.CustomCodeView!.Properties.Count);
            // the canonical type should be changed
            Assert.AreEqual(1, modelTypeProvider.CanonicalView!.Properties.Count);

            var modelProp = modelTypeProvider.CanonicalView.Properties[0];
            Assert.AreEqual("Prop1", modelProp.Name);
            Assert.IsTrue(modelProp.Type.IsNullable);
            Assert.IsFalse(modelProp.Body.HasSetter);
            Assert.AreEqual("global::Sample.Models.Foo?", modelProp.Type.ToString());
            Assert.AreEqual("Sample.Models", modelProp.Type.Namespace);
        }

        [Test]
        public async Task CanChangeExtensibleEnumToEnum()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Updated to use Int32Enum with collection expression for values
            var inputEnum = InputFactory.Int32Enum(
                "mockInputModel",
                [("val1", 1), ("val2", 2), ("val3", 3)],
                isExtensible: true
            );
            var enumProvider = EnumProvider.Create(inputEnum);

            Assert.IsTrue(enumProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public | TypeSignatureModifiers.Enum));
            Assert.AreEqual(3, enumProvider.EnumValues.Count);
            Assert.AreEqual("Val1", enumProvider.EnumValues[0].Name);
            Assert.AreEqual("Val2", enumProvider.EnumValues[1].Name);
            Assert.AreEqual("Val3", enumProvider.EnumValues[2].Name);
        }

        [Test]
        public async Task CanAddProperties()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("Prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);
            var customCodeView = modelTypeProvider.CustomCodeView;

            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the custom properties shouldn't be added to the model provider
            Assert.AreEqual(1, modelTypeProvider.Properties.Count);
            Assert.AreEqual("Prop1", modelTypeProvider.Properties[0].Name);

            // the custom properties shouldn't be parameters of the model's ctor
            var modelCtors = modelTypeProvider.Constructors;
            foreach (var ctor in modelCtors)
            {
                Assert.IsFalse(ctor.Signature.Parameters.Any(p => p.Name == "newProperty" || p.Name == "newProperty2"));
            }

            // the custom properties should be added to the custom code view
            Assert.AreEqual(2, customCodeView!.Properties.Count);
            Assert.AreEqual("NewProperty", customCodeView.Properties[0].Name);
            Assert.AreEqual(new CSharpType(typeof(int)), customCodeView.Properties[0].Type);
            Assert.AreEqual(MethodSignatureModifiers.Public, customCodeView.Properties[0].Modifiers);
            Assert.IsTrue(customCodeView.Properties[0].Body.HasSetter);

            Assert.AreEqual("NewProperty2", customCodeView.Properties[1].Name);
            Assert.AreEqual(new CSharpType(typeof(string)), customCodeView.Properties[1].Type);
            Assert.AreEqual(MethodSignatureModifiers.Public, customCodeView.Properties[1].Modifiers);
            Assert.IsFalse(customCodeView.Properties[1].Body.HasSetter);
        }

        [Test]
        public async Task CanRemoveProperty()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] {
                    InputFactory.Model("mockInputModel", properties: new[] {
                        InputFactory.Property("Prop1", InputPrimitiveType.String)
                    })
                },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();
            await csharpGen.ExecuteAsync();
            Assert.AreEqual(0, mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel").Properties.Count);
        }

        [Test]
        public async Task CanRemoveField()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [InputFactory.Model("mockInputModel", properties: [])],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();
            await csharpGen.ExecuteAsync();
            Assert.AreEqual(0, mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel").Fields.Count);
        }

        [Test]
        public async Task CanChangeEnumMemberName()
        {
            var inputEnum = InputFactory.Int32Enum("mockInputModel", [("Red", 1), ("Green", 2), ("Blue", 3)]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputEnumTypes: [inputEnum],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var enumProvider = EnumProvider.Create(inputEnum);
            var customCodeView = enumProvider.CustomCodeView;

            Assert.IsNotNull(enumProvider);

            // validate the enum provider uses the custom member name
            Assert.AreEqual(3, enumProvider!.EnumValues.Count);
            Assert.AreEqual("Red", enumProvider.EnumValues[0].Name);
            Assert.AreEqual("Green", enumProvider.EnumValues[1].Name);
            Assert.AreEqual("SkyBlue", enumProvider.EnumValues[2].Name);

            // the members should be added to the custom code view with the custom member names
            Assert.IsNotNull(customCodeView);
            Assert.AreEqual(3, customCodeView?.Fields.Count);
            Assert.AreEqual("Red", customCodeView?.Fields[0].Name);
            Assert.AreEqual("Green", customCodeView?.Fields[1].Name);
            Assert.AreEqual("SkyBlue", customCodeView?.Fields[2].Name);
        }

        // Validates that if a spec property is customized, then the property is not generated and the custom property
        // is used instead
        [Test]
        public async Task DoesNotGenerateExistingProperty()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [
                    InputFactory.Model(
                        "mockInputModel",
                        // use Input so that we generate a public ctor
                        usage: InputModelTypeUsage.Input,
                        properties:
                        [
                            InputFactory.Property("Prop1", InputFactory.Array(InputPrimitiveType.String), isRequired: true),
                        ])
                ],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();
            await csharpGen.ExecuteAsync();

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.FirstOrDefault(t => t is ModelProvider);
            Assert.IsNotNull(modelTypeProvider);
            var customCodeView = modelTypeProvider!.CustomCodeView;

            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // the custom property shouldn't be added to the model provider
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);

            // the custom property should still be parameters of the model's ctor
            var modelCtors = modelTypeProvider.Constructors;
            foreach (var ctor in modelCtors)
            {
                Assert.IsTrue(ctor.Signature.Parameters.Any(p => p.Name == "prop1"));
            }

            // the custom property should be added to the custom code view
            Assert.AreEqual(1, customCodeView!.Properties.Count);
            Assert.AreEqual("Prop1", customCodeView.Properties[0].Name);
            Assert.AreEqual(new CSharpType(typeof(IList<string>)), customCodeView.Properties[0].Type);
            Assert.AreEqual(MethodSignatureModifiers.Internal, customCodeView.Properties[0].Modifiers);
            Assert.IsTrue(customCodeView.Properties[0].Body.HasSetter);
        }

        // Validates that if a custom property is added to the base model, and a property with the same name exists in the derived model,
        // then the derived model property is not generated and the custom property is used instead.
        [Test]
        public async Task DoesNotGenerateCustomPropertyFromBase()
        {
            var baseModel = InputFactory.Model(
                "baseModel",
                usage: InputModelTypeUsage.Input,
                properties: [InputFactory.Property("BaseProp", InputPrimitiveType.Int32, isRequired: true)]);
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [
                    InputFactory.Model(
                        "mockInputModel",
                        // use Input so that we generate a public ctor
                        usage: InputModelTypeUsage.Input,
                        properties:
                        [
                            InputFactory.Property("Prop1", InputPrimitiveType.Int32, isRequired: true),
                        ],
                        baseModel: baseModel),
                ],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();
            await csharpGen.ExecuteAsync();

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.FirstOrDefault(t => t is ModelProvider && t.Name == "MockInputModel");
            Assert.IsNotNull(modelTypeProvider);

            var baseModelTypeProvider = (modelTypeProvider as ModelProvider)?.BaseModelProvider;
            Assert.IsNotNull(baseModelTypeProvider);
            var customCodeView = baseModelTypeProvider!.CustomCodeView;
            Assert.IsNotNull(customCodeView);
            Assert.IsNull(modelTypeProvider!.CustomCodeView);

            AssertCommon(baseModelTypeProvider, "Sample.Models", "BaseModel");

            Assert.AreEqual(1, baseModelTypeProvider!.Properties.Count);
            Assert.AreEqual("BaseProp", baseModelTypeProvider.Properties[0].Name);
            Assert.AreEqual(new CSharpType(typeof(int)), baseModelTypeProvider.Properties[0].Type);
            Assert.AreEqual(1, customCodeView!.Properties.Count);
            Assert.AreEqual("Prop1", customCodeView.Properties[0].Name);
            // the spec property shouldn't be added to the model provider since a custom property with the same name exists
            Assert.AreEqual(0, modelTypeProvider.Properties.Count);

            // the custom property should not be parameters of the model's ctor
            var modelCtors = modelTypeProvider.Constructors;
            foreach (var ctor in modelCtors)
            {
                Assert.IsFalse(ctor.Signature.Parameters.Any(p => p.Name == "prop1"));
            }
        }

        [Test]
        public async Task CanReplaceConstructor()
        {
            var subModel = InputFactory.Model(
                "subModel",
                usage: InputModelTypeUsage.Input,
                properties: new[] { InputFactory.Property("SubProperty", InputPrimitiveType.Int32) });

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] {
                    InputFactory.Model(
                        "mockInputModel",
                        // use Input so that we generate a public ctor
                        usage: InputModelTypeUsage.Input,
                        properties: new[]
                        {
                            InputFactory.Property("Prop1", InputPrimitiveType.String),
                            InputFactory.Property("SubModel", subModel)
                        })
                },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();

            await csharpGen.ExecuteAsync();

            // The generated code should not contain any ctors
            Assert.IsEmpty(mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel").Constructors);
        }

        [Test]
        public async Task CanReplaceField()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] {
                    InputFactory.Model(
                        "mockInputModel",
                        // use Input so that we generate a public ctor
                        usage: InputModelTypeUsage.Input,
                        properties: []),
                },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();

            await csharpGen.ExecuteAsync();

            // The generated code should not contain any fields
            Assert.IsEmpty(mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel").Fields);
        }

        [Test]
        public async Task DoesNotReplaceDefaultConstructorIfNotCustomized()
        {
            var mockGenerator = MockHelpers.LoadMockGenerator(
                inputModelTypes: new[] {
                    InputFactory.Model(
                        "mockInputModel",
                        // use Input so that we generate a public ctor
                        usage: InputModelTypeUsage.Input,
                        properties: new[] { InputFactory.Property("Prop1", InputPrimitiveType.String) })
                });
            var csharpGen = new CSharpGen();

            await csharpGen.ExecuteAsync();

            var ctors = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel").Constructors;
            Assert.AreEqual(2, ctors.Count);
            Assert.IsTrue(ctors.Any(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)));
            Assert.IsTrue(ctors.Any(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal)));
        }

        // Validates that if a required literal property is customized, then the default ctor
        // does not include the custom property as a parameter.
        [Test]
        public async Task DoesNotIncludeReqCustomLiteralInDefaultCtor()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [
                    InputFactory.Model(
                        "mockInputModel",
                        usage: InputModelTypeUsage.Input,
                        properties:
                        [
                            InputFactory.Property("Prop1", InputFactory.Literal.String("bar", name: "originalEnum"), isRequired: true),
                            InputFactory.Property("Prop2", InputPrimitiveType.String, isRequired: true),
                        ])
                    ],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();

            await csharpGen.ExecuteAsync();

            var ctors = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel").Constructors;
            Assert.AreEqual(2, ctors.Count);

            var publicCtor = ctors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(publicCtor);

            var ctorParams = publicCtor!.Signature.Parameters;

            // should not have the custom required literal property
            Assert.AreEqual(1, ctorParams.Count);
            Assert.AreEqual("prop2", ctorParams[0].Name);
        }

        [Test]
        public async Task DoesNotIncludeReqCustomFieldLiteralInDefaultCtor()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [
                    InputFactory.Model(
                        "mockInputModel",
                        usage: InputModelTypeUsage.Input,
                        properties:
                        [
                            InputFactory.Property("Prop1", InputFactory.Literal.String("bar"), isRequired: true),
                            InputFactory.Property("Prop2", InputPrimitiveType.String, isRequired: true),
                        ])
                    ],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();

            await csharpGen.ExecuteAsync();

            var ctors = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel").Constructors;
            Assert.AreEqual(2, ctors.Count);

            var publicCtor = ctors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(publicCtor);

            var ctorParams = publicCtor!.Signature.Parameters;

            // should not have the custom required literal property
            Assert.AreEqual(1, ctorParams.Count);
            Assert.AreEqual("prop2", ctorParams[0].Name);
        }

        [Test]
        public async Task CanChangeModelToAbstract()
        {
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: new[] {
                    InputFactory.Model(
                        "mockInputModel",
                        // use Input so that we generate a public ctor
                        usage: InputModelTypeUsage.Input,
                        properties: []),
                },
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var csharpGen = new CSharpGen();

            await csharpGen.ExecuteAsync();

            // The generated type should be abstract
            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            Assert.IsTrue(modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract));
            Assert.IsTrue(modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public));
            Assert.IsFalse(modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Sealed));

            // There should be no model factory as there are no constructible models
            Assert.IsEmpty(mockGenerator.Object.OutputLibrary.TypeProviders.Where(t => t is ModelFactoryProvider));
        }

        [Test]
        public async Task CanCustomizePropertyIntoReadOnlyMemory()
        {
            var modelProp = InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.Int32));
            var inputModel = InputFactory.Model("mockInputModel", properties: [modelProp], usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelFactoryProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t is ModelFactoryProvider);
            Assert.IsNotNull(modelFactoryProvider);
            var writer = new TypeProviderWriter(modelFactoryProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task CanCustomizeDiscriminatorModel()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProp = InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.Int32));
            var discriminatorValues = InputFactory.StringEnum(
                "discriminatorValue",
                [("Foo", "foo"), ("Bar", "bar")],
                usage: InputModelTypeUsage.Input,
                isExtensible: true);
            var discriminatorProp = InputFactory.Property("discriminator", discriminatorValues, isDiscriminator: true, isRequired: true);
            var fooModel = InputFactory.Model("fooModel", properties: [modelProp, discriminatorProp], usage: InputModelTypeUsage.Json, discriminatedKind: "foo");
            var barModel = InputFactory.Model("barModel", properties: [modelProp, discriminatorProp], usage: InputModelTypeUsage.Json, discriminatedKind: "bar");
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties: [modelProp, discriminatorProp],
                derivedModels: [fooModel, barModel], usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, fooModel, barModel],
                inputEnumTypes: [discriminatorValues],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t is ModelProvider && t.Name == "FooModel");
            Assert.IsNotNull(modelProvider);
            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task CanChangeFrameworkTypeToCustomEnum()
        {
            // simulates a constant literal value that comes in from the emitter as an enum value
            var inputEnum = InputFactory.EnumMember.String("mockInputEnum", "val1", InputFactory.StringEnum("foo", []));
            var modelProp = InputFactory.Property("prop1", inputEnum);
            var inputModel = InputFactory.Model("mockInputModel", properties: [modelProp], usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t is ModelProvider);
            Assert.AreEqual(0, modelProvider.Properties.Count);
            Assert.AreEqual(1, modelProvider.CustomCodeView!.Properties.Count);
            Assert.AreEqual("Prop1", modelProvider.CustomCodeView.Properties[0].Name);
            Assert.AreEqual("CustomEnum", modelProvider.CustomCodeView.Properties[0].Type.Name);
            Assert.IsTrue(modelProvider.CustomCodeView.Properties[0].Type.IsLiteral);

            Assert.AreEqual(1, modelProvider.CanonicalView!.Properties.Count);
        }

        [Test]
        public async Task CanCustomizeTypeRenamedInVisitor()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var inputModel = InputFactory.Model("mockInputModel");
            var modelTypeProvider = new ModelProvider(inputModel);

            // Simulate a visitor that renames the type
            modelTypeProvider.Update(name: "RenamedModel");
            // Type should be renamed to the visitor value
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.Type.Name);

            Assert.IsNotNull(modelTypeProvider.CustomCodeView);
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.CustomCodeView!.Name);
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.Type.Name);
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.CanonicalView.Type.Name);
        }

        [Test]
        public async Task CanCustomizeTypeWithChangedNamespaceInVisitor()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var inputModel = InputFactory.Model("mockInputModel", properties: []);
            var modelTypeProvider = new ModelProvider(inputModel);

            // Simulate a visitor that changes the namespace of the type
            modelTypeProvider.Update(@namespace: "NewNamespace");
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.Type.Name);
            Assert.AreEqual("NewNamespace", modelTypeProvider.Type.Namespace);

            Assert.IsNotNull(modelTypeProvider.CustomCodeView);
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.CustomCodeView!.Name);
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.Type.Name);
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.CanonicalView.Type.Name);
            Assert.AreEqual("NewNamespace", modelTypeProvider.Type.Namespace);
            Assert.AreEqual("NewNamespace", modelTypeProvider.CanonicalView.Type.Namespace);
        }

        [Test]
        public async Task CanChangeTypeNameAfterTypeNamespace()
        {
            await MockHelpers.LoadMockGeneratorAsync();
            var inputModel = InputFactory.Model("mockInputModel", properties: []);
            var modelTypeProvider = new ModelProvider(inputModel);

            // Simulate a visitor that changes the namespace of the type
            modelTypeProvider.Update(@namespace: "NewNamespace");
            Assert.AreEqual("MockInputModel", modelTypeProvider.Type.Name);
            Assert.AreEqual("NewNamespace", modelTypeProvider.Type.Namespace);

            // Simulate a visitor that changes the name of the type
            modelTypeProvider.Update(name: "CustomizedTypeName");
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.Type.Name);
            Assert.AreEqual("NewNamespace", modelTypeProvider.Type.Namespace);

            Assert.IsNull(modelTypeProvider.CustomCodeView);
        }

        [Test]
        public async Task CanChangeTypeNamespaceAfterTypeName()
        {
            await MockHelpers.LoadMockGeneratorAsync();
            var inputModel = InputFactory.Model("mockInputModel", properties: []);
            var modelTypeProvider = new ModelProvider(inputModel);

            // Simulate a visitor that changes the name of the type
            modelTypeProvider.Update(name: "CustomizedTypeName");
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.Type.Name);
            Assert.AreEqual("Sample.Models", modelTypeProvider.Type.Namespace);

            // Simulate a visitor that changes the namespace of the type
            modelTypeProvider.Update(@namespace: "NewNamespace");
            Assert.AreEqual("CustomizedTypeName", modelTypeProvider.Type.Name);
            Assert.AreEqual("NewNamespace", modelTypeProvider.Type.Namespace);

            Assert.IsNull(modelTypeProvider.CustomCodeView);
        }

        [Test]
        public void CanCustomizeWithVisitor()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model("mockInputModel");
            var modelTypeProvider = new ModelProvider(inputModel);

            // Ensure the relative file path is not cached with the old name
            _ = modelTypeProvider.RelativeFilePath;

            // Simulate a visitor that renames the type
            modelTypeProvider.Update(name: "RenamedModel");
            // Type should be renamed to the visitor value
            Assert.AreEqual("RenamedModel", modelTypeProvider.Type.Name);

            Assert.IsNull(modelTypeProvider.CustomCodeView);
            Assert.AreEqual("RenamedModel", modelTypeProvider.Type.Name);
            Assert.AreEqual("RenamedModel", modelTypeProvider.CanonicalView.Type.Name);

            // relative file path should use the new name
            var expected = Path.Join("src", "Generated", "Models", "RenamedModel.cs");
            Assert.AreEqual(expected, modelTypeProvider.RelativeFilePath);
        }

        [Test]
        public async Task CanCustomizeLiteralEnumProperty()
        {
            var inputModel = InputFactory.Model(
                "mockInputModel",
                properties:
                [
                    InputFactory.Property(
                        "prop1",
                        InputFactory.EnumMember.String("mockInputEnum", "val1", InputFactory.StringEnum("foo", [])), isRequired: true)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.SingleOrDefault(t => t is ModelProvider);
            Assert.IsNotNull(modelTypeProvider);

            var canonicalView = modelTypeProvider!.CanonicalView;
            Assert.IsNotNull(canonicalView);
            Assert.AreEqual(1, canonicalView.Properties.Count);
            Assert.AreEqual("Prop1", canonicalView.Properties[0].Name);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsLiteral);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsEnum);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsPublic);
            Assert.AreEqual("MockInputEnum", canonicalView.Properties[0].Type.Name);
            Assert.AreEqual("Sample.Models", canonicalView.Properties[0].Type.Namespace);

            // required property should be filtered from model factory method parameter
            var modelFactoryProvider = mockGenerator.Object.OutputLibrary.TypeProviders.SingleOrDefault(t => t is ModelFactoryProvider);
            Assert.IsNotNull(modelFactoryProvider);
            var modelFactoryMethod = modelFactoryProvider!.Methods.SingleOrDefault(m => m.Signature.Name == "MockInputModel");
            Assert.IsNotNull(modelFactoryMethod);
            Assert.AreEqual(0, modelFactoryMethod!.Signature.Parameters.Count);

            // default value should be passed in the model factory method body
            var result = modelFactoryMethod.BodyStatements!.ToDisplayString();
            StringAssert.Contains("global::Sample.Models.MockInputEnum.Val1", result);
        }

        [Test]
        public async Task CanCustomizeLiteralStringProperty()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var stringLiteral = InputFactory.Literal.String("literalValue");
            var inputModel = InputFactory.Model("mockInputModel", properties: [InputFactory.Property("prop1", stringLiteral)]);
            var modelTypeProvider = new ModelProvider(inputModel);

            var canonicalView = modelTypeProvider.CanonicalView;
            Assert.IsNotNull(canonicalView);
            Assert.AreEqual(1, canonicalView.Properties.Count);
            Assert.AreEqual("Prop1", canonicalView.Properties[0].Name);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsLiteral);
            Assert.AreEqual(typeof(string), canonicalView.Properties[0].Type.FrameworkType);
            var body = canonicalView.Properties[0].Body as AutoPropertyBody;
            Assert.AreEqual("\"val1\"", body!.InitializationExpression!.ToDisplayString());
        }

        [Test]
        public async Task CanCustomizeLiteralIntProperty()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var intLiteral = InputFactory.Literal.Int32(42);
            var inputModel = InputFactory.Model("mockInputModel", properties: [InputFactory.Property("prop1", intLiteral)]);
            var modelTypeProvider = new ModelProvider(inputModel);

            var canonicalView = modelTypeProvider.CanonicalView;
            Assert.IsNotNull(canonicalView);
            Assert.AreEqual(1, canonicalView.Properties.Count);
            Assert.AreEqual("Prop1", canonicalView.Properties[0].Name);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsLiteral);
            Assert.AreEqual(typeof(int), canonicalView.Properties[0].Type.FrameworkType);
            var body = canonicalView.Properties[0].Body as AutoPropertyBody;
            Assert.AreEqual("42", body!.InitializationExpression!.ToDisplayString());
        }

        [Test]
        public async Task CanCustomizeLiteralBoolProperty()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var boolLiteral = InputFactory.Literal.Bool(true);
            var inputModel = InputFactory.Model("mockInputModel", properties: [InputFactory.Property("prop1", boolLiteral)]);
            var modelTypeProvider = new ModelProvider(inputModel);

            var canonicalView = modelTypeProvider.CanonicalView;
            Assert.IsNotNull(canonicalView);
            Assert.AreEqual(1, canonicalView.Properties.Count);
            Assert.AreEqual("Prop1", canonicalView.Properties[0].Name);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsLiteral);
            Assert.AreEqual(typeof(bool), canonicalView.Properties[0].Type.FrameworkType);
            var body = canonicalView.Properties[0].Body as AutoPropertyBody;
            Assert.AreEqual("true", body!.InitializationExpression!.ToDisplayString());
        }

        [Test]
        public async Task CanCustomizeNullableStructProperty()
        {
            var inputEnum = InputFactory.StringEnum("someStruct", [("Foo", "foo")], isExtensible: true);
            var inputModel = InputFactory.Model("mockInputModel", properties: [InputFactory.Property("prop1", inputEnum)]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                inputEnumTypes: [inputEnum],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = new ModelProvider(inputModel);

            var canonicalView = modelTypeProvider.CanonicalView;
            Assert.IsNotNull(canonicalView);
            Assert.AreEqual(1, canonicalView.Properties.Count);
            Assert.AreEqual("Prop1", canonicalView.Properties[0].Name);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsEnum);
            Assert.AreEqual("SomeStruct", canonicalView.Properties[0].Type.Name);
            Assert.AreEqual("Sample.Models", canonicalView.Properties[0].Type.Namespace);
            Assert.IsTrue(canonicalView.Properties[0].Type.IsNullable);
        }

        [Test]
        public void CanCustomizeRelativeFilePath()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model("mockInputModel");
            var modelTypeProvider = new ModelProvider(inputModel);

            // Simulate a visitor that modifies relative file path
            var updatedRelativeFilePath = Path.Join("src", "Generated", "Models", "MockInputModel.cs");
            modelTypeProvider.Update(relativeFilePath: updatedRelativeFilePath);

            Assert.AreEqual(updatedRelativeFilePath, modelTypeProvider.RelativeFilePath);
        }

        [Test]
        public async Task CanCustomizeModelNameWithCustomizedNamespace()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);

            var namespaceVisitor = new TestNamespaceVisitor();
            var nameVisitor = new TestNameVisitor();
            var updatedModel = nameVisitor.InvokeVisit(namespaceVisitor.InvokeVisit(modelTypeProvider)!);
            Assert.IsNotNull(updatedModel);
            Assert.AreEqual("CustomizedModel", updatedModel!.Name);
            Assert.AreEqual("NewNamespace", updatedModel.Type.Namespace);
        }

        [Test]
        public async Task CanCustomizeAccessibilityWithCustomizedNamespace()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String))
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);

            var namespaceVisitor = new TestNamespaceVisitor();
            var nameVisitor = new TestNameVisitor();
            var updatedModel = nameVisitor.InvokeVisit(namespaceVisitor.InvokeVisit(modelTypeProvider)!);
            Assert.IsNotNull(updatedModel);
            Assert.AreEqual("CustomizedModel", updatedModel!.Name);
            Assert.AreEqual("NewNamespace", updatedModel.Type.Namespace);
            Assert.IsTrue(updatedModel.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Internal));
        }

        [Test]
        public async Task DiscriminatorPropertyNotGeneratedIfOnCustomizedBase()
        {
            var childModel = InputFactory.Model("mockInputModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String, isDiscriminator: true)], usage: InputModelTypeUsage.Json);
            var baseModel = InputFactory.Model(
                "mockInputModelBase",
                properties: [InputFactory.Property("prop1", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [childModel, baseModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // should not have the additionalProperties dictionary
            Assert.AreEqual(0, modelProvider.Fields.Count);
            Assert.IsNotNull(modelProvider.BaseType);
            Assert.AreEqual(0, modelProvider.Properties.Count);

            Assert.IsNotNull(modelProvider.BaseTypeProvider);
            Assert.AreEqual(1, modelProvider.BaseTypeProvider!.Properties.Count);
            Assert.AreEqual("Prop1", modelProvider.BaseTypeProvider.Properties[0].Name);

            Assert.AreEqual("MockInputModelBase", modelProvider.BaseType!.Name);
            Assert.AreEqual("Sample.Models", modelProvider.BaseType!.Namespace);
        }

        [Test]
        public async Task CanCustomizeBaseModelWithSpecBase()
        {
            var specBaseModel = InputFactory.Model(
                "specBaseModel",
                properties: [InputFactory.Property("specBaseProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);
            var customBaseModel = InputFactory.Model(
                "customBaseModel",
                properties: [InputFactory.Property("customBaseProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);
            var childModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("childProp", InputPrimitiveType.String)],
                baseModel: specBaseModel,
                usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [childModel, specBaseModel, customBaseModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");

            // should have customized base type, not the spec base type
            Assert.IsNotNull(modelProvider.BaseType);
            Assert.IsNotNull(modelProvider.BaseTypeProvider);
            Assert.AreEqual("CustomBaseModel", modelProvider.BaseType!.Name);
            Assert.AreEqual("Sample.Models", modelProvider.BaseType!.Namespace);
            Assert.AreEqual(1, modelProvider.BaseTypeProvider!.Properties.Count);
            Assert.AreEqual("CustomBaseProp", modelProvider.BaseTypeProvider.Properties[0].Name);
        }

        [Test]
        public async Task CanAddPropertyReferencingGeneratedType()
        {
            // Create Bar model that will be referenced by the custom property
            var barModel = InputFactory.Model("Bar", properties: [
                InputFactory.Property("b", InputPrimitiveType.String)
            ], usage: InputModelTypeUsage.Input);

            var inputModel = InputFactory.Model("mockInputModel", properties: [
                InputFactory.Property("Prop1", InputPrimitiveType.String)
            ], usage: InputModelTypeUsage.Input);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, barModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // Validate that the custom property Bars exists in the canonical view
            var barsProperty = modelTypeProvider.CanonicalView.Properties.FirstOrDefault(p => p.Name == "Bars");
            Assert.IsNotNull(barsProperty, "Bars property should exist in canonical view");

            // Validate that the Bars property has IList<Bar> type with proper namespace
            Assert.IsTrue(barsProperty!.Type.IsList);
            var elementType = barsProperty.Type.ElementType;
            Assert.AreEqual("Bar", elementType.Name);
            Assert.AreEqual("Sample.Models", elementType.Namespace, "Bar type should have proper namespace");
            Assert.IsFalse(string.IsNullOrEmpty(elementType.Namespace), "Element type namespace should not be empty");
        }

        [Test]
        public async Task CanAddPropertyReferencingRenamedGeneratedType()
        {
            // Create Bar model that will be renamed to RenamedBar via CodeGenType
            var barModel = InputFactory.Model("Bar", properties: [
                InputFactory.Property("b", InputPrimitiveType.String)
            ], usage: InputModelTypeUsage.Input);

            var inputModel = InputFactory.Model("mockInputModel", properties: [
                InputFactory.Property("Prop1", InputPrimitiveType.String)
            ], usage: InputModelTypeUsage.Input);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, barModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelTypeProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel");
            AssertCommon(modelTypeProvider, "Sample.Models", "MockInputModel");

            // Validate that the custom property RenamedBars exists in the canonical view
            var renamedBarsProperty = modelTypeProvider.CanonicalView.Properties.FirstOrDefault(p => p.Name == "RenamedBars");
            Assert.IsNotNull(renamedBarsProperty, "RenamedBars property should exist in canonical view");

            // Validate that the RenamedBars property has IList<RenamedBar> type with proper namespace
            // Even though Bar is the TypeSpec name, the C# code uses RenamedBar
            Assert.IsTrue(renamedBarsProperty!.Type.IsList);
            var elementType = renamedBarsProperty.Type.ElementType;
            Assert.AreEqual("RenamedBar", elementType.Name);
            Assert.AreEqual("Sample.Models", elementType.Namespace, "RenamedBar type should have proper namespace");
            Assert.IsFalse(string.IsNullOrEmpty(elementType.Namespace), "Element type namespace should not be empty");
        }

        private class NameSpaceVisitor : LibraryVisitor
        {
            protected override TypeProvider? VisitType(TypeProvider type)
            {
                if (type is ModelProvider model)
                {
                    model.Update(@namespace: "NewNamespace");
                }
                return base.VisitType(type);
            }
        }

        private class NameVisitor : LibraryVisitor
        {
            protected override TypeProvider? VisitType(TypeProvider type)
            {
                if (type is ModelProvider model)
                {
                    model.Update(name: "CustomizedModel");
                }
                return base.VisitType(type);
            }
        }

        private class TestNamespaceVisitor : NameSpaceVisitor
        {
            public TypeProvider? InvokeVisit(TypeProvider type)
            {
                return base.VisitType(type);
            }
        }

        [Test]
        public async Task CanCustomizeBaseModelToRenamedGeneratedModel()
        {
            // This test verifies that when a base model is renamed (e.g., by a library visitor),
            // a child model whose custom code inherits from the renamed name correctly resolves the base type.
            // The base model is NOT defined in custom code, so Roslyn cannot resolve the namespace.
            var baseModel = InputFactory.Model(
                "baseModel",
                properties: [InputFactory.Property("baseProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);
            var childModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("childProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [childModel, baseModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            // Simulate a visitor renaming the base model (e.g., adding a "Resource" suffix)
            mockGenerator.Object.AddVisitor(new BaseModelRenameVisitor("BaseModel", "RenamedBaseModel"));

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel") as ModelProvider;

            Assert.IsNotNull(modelProvider);
            Assert.IsNotNull(modelProvider!.BaseModelProvider);
            Assert.IsNotNull(modelProvider.BaseType);
            Assert.AreEqual("RenamedBaseModel", modelProvider.BaseType!.Name);
            Assert.AreEqual("Sample.Models", modelProvider.BaseType!.Namespace);
            Assert.AreEqual(1, modelProvider.BaseModelProvider!.Properties.Count);
            Assert.AreEqual("BaseProp", modelProvider.BaseModelProvider.Properties[0].Name);
        }

        private class BaseModelRenameVisitor : LibraryVisitor
        {
            private readonly string _originalName;
            private readonly string _newName;

            public BaseModelRenameVisitor(string originalName, string newName)
            {
                _originalName = originalName;
                _newName = newName;
            }

            protected internal override ModelProvider? PreVisitModel(InputModelType model, ModelProvider? type)
            {
                if (type != null && model.Name.ToIdentifierName() == _originalName)
                {
                    type.Update(name: _newName);
                }
                return type;
            }
        }

        [Test]
        public async Task CanCustomizeBaseModelToExternalType()
        {
            // This test verifies that a model can be customized to inherit from an external base type
            // that is not generated during the current generation run (e.g., from another assembly)
            var childModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("childProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [childModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel") as ModelProvider;

            // Should have customized base type from external assembly
            Assert.IsNotNull(modelProvider);
            Assert.IsNotNull(modelProvider!.BaseType);
            Assert.IsNotNull(modelProvider.BaseTypeProvider);
            Assert.AreEqual("ExternalBaseModel", modelProvider.BaseType!.Name);
            Assert.AreEqual("Sample.Models", modelProvider.BaseType!.Namespace);

            // The BaseModelProvider should be null since the base is not a generated model
            Assert.IsNull(modelProvider.BaseModelProvider);

            // BaseTypeProvider should be NamedTypeSymbolProvider because ExternalBaseModel
            // is defined in the same file and will be found in the customization compilation
            Assert.IsInstanceOf<NamedTypeSymbolProvider>(modelProvider.BaseTypeProvider,
                "ExternalBaseModel is in the customization compilation and should use NamedTypeSymbolProvider");

            // It should have the properties from the symbol
            // ExternalBaseModel has 2 properties: ExternalProperty and ExternalDictionary
            Assert.AreEqual(2, modelProvider.BaseTypeProvider!.Properties.Count,
                "ExternalBaseModel should have ExternalProperty and ExternalDictionary");
            var externalPropertyNames = modelProvider.BaseTypeProvider.Properties.Select(p => p.Name).ToList();
            Assert.Contains("ExternalProperty", externalPropertyNames);
            Assert.Contains("ExternalDictionary", externalPropertyNames);
        }

        [Test]
        public async Task CanCustomizeBaseModelToSystemType()
        {
            // This test verifies that a model can be customized to inherit from a system type
            // (e.g., System.Exception) which simulates inheriting from types like
            // Azure.ResourceManager.TrackedResourceData that are from referenced assemblies.
            var childModel = InputFactory.Model(
                "mockInputModel",
                properties: [InputFactory.Property("childProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [childModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel") as ModelProvider;

            // Should have customized base type from system library
            Assert.IsNotNull(modelProvider);
            Assert.IsNotNull(modelProvider!.BaseType);
            Assert.IsNotNull(modelProvider.BaseTypeProvider);
            Assert.AreEqual("Exception", modelProvider.BaseType!.Name);
            Assert.AreEqual("System", modelProvider.BaseType!.Namespace);

            // The BaseModelProvider should be null since the base is not a generated model
            Assert.IsNull(modelProvider.BaseModelProvider);

            // System types from referenced assemblies are found in the customization compilation
            // so inherited members can be represented by normal property providers.
            Assert.IsInstanceOf<NamedTypeSymbolProvider>(modelProvider.BaseTypeProvider,
                "System.Exception is from a referenced assembly and should use NamedTypeSymbolProvider");
        }

        [Test]
        public async Task CanCustomizeSpecBaseModelToSystemType()
        {
            // This verifies that a custom partial base type wins even when the input model
            // has a TypeSpec base model. Otherwise the generated partial would keep the
            // TypeSpec base and conflict with the custom partial declaration.
            var specBaseModel = InputFactory.Model(
                "specBaseModel",
                properties: [InputFactory.Property("specBaseProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);
            var childModel = InputFactory.Model(
                "mockInputModel",
                properties: [
                    InputFactory.Property("message", InputPrimitiveType.String),
                    InputFactory.Property("childProp", InputPrimitiveType.String),
                ],
                baseModel: specBaseModel,
                usage: InputModelTypeUsage.Json);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [childModel, specBaseModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MockInputModel") as ModelProvider;

            Assert.IsNotNull(modelProvider);
            Assert.IsNotNull(modelProvider!.BaseType);
            Assert.AreEqual("Exception", modelProvider.BaseType!.Name);
            Assert.AreEqual("System", modelProvider.BaseType!.Namespace);
            Assert.IsNull(modelProvider.BaseModelProvider, "The TypeSpec base model should not be used when custom code declares a system base type.");
            Assert.IsInstanceOf<NamedTypeSymbolProvider>(modelProvider.BaseTypeProvider);
            Assert.That(modelProvider.Properties.Select(p => p.Name), Does.Not.Contain("Message"));
            Assert.That(modelProvider.Properties.Select(p => p.Name), Does.Contain("ChildProp"));

            var modelContent = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.That(modelContent, Does.Contain("public partial class MockInputModel : global::System.Exception"));
            Assert.That(modelContent, Does.Not.Contain("SpecBaseModel"));
            Assert.That(modelContent, Does.Not.Contain("public string Message"));
        }

        [Test]
        public async Task CanCustomizeSpecBaseModelToSystemObjectModelProvider()
        {
            // This verifies the generator-specific system model path used by management-plane
            // generators: a custom base type can resolve to a SystemObjectModelProvider in
            // CSharpTypeMap, and generated members inherited from that mapped provider are filtered.
            var specBaseModel = InputFactory.Model(
                "specBaseModel",
                properties: [InputFactory.Property("specBaseProp", InputPrimitiveType.String)],
                usage: InputModelTypeUsage.Json);
            var childModel = InputFactory.Model(
                "mockInputModel",
                properties: [
                    InputFactory.Property("id", InputPrimitiveType.String),
                    InputFactory.Property("name", InputPrimitiveType.String),
                    InputFactory.Property("childProp", InputPrimitiveType.String),
                ],
                baseModel: specBaseModel,
                usage: InputModelTypeUsage.Json);
            var systemInputModel = InputFactory.Model(
                "ResourceData",
                properties: [
                    InputFactory.Property("id", InputPrimitiveType.String),
                    InputFactory.Property("name", InputPrimitiveType.String),
                ],
                usage: InputModelTypeUsage.Json);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [childModel, specBaseModel, systemInputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var customBaseType = CreateSystemCSharpType("ResourceData", "TestFramework");
            CodeModelGenerator.Instance.TypeFactory.CSharpTypeMap[customBaseType] = new SystemObjectModelProvider(customBaseType, systemInputModel);

            var modelProvider = new ModelProvider(childModel);

            Assert.IsNotNull(modelProvider.BaseType);
            Assert.AreEqual("ResourceData", modelProvider.BaseType!.Name);
            Assert.AreEqual("TestFramework", modelProvider.BaseType!.Namespace);
            Assert.IsInstanceOf<SystemObjectModelProvider>(modelProvider.BaseTypeProvider);
            Assert.That(modelProvider.Properties.Select(p => p.Name), Does.Not.Contain("Id"));
            Assert.That(modelProvider.Properties.Select(p => p.Name), Does.Not.Contain("Name"));
            Assert.That(modelProvider.Properties.Select(p => p.Name), Does.Contain("ChildProp"));

            var modelContent = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.That(modelContent, Does.Contain("public partial class MockInputModel : global::TestFramework.ResourceData"));
            Assert.That(modelContent, Does.Not.Contain("public string Id"));
            Assert.That(modelContent, Does.Not.Contain("public string Name"));
        }

        [Test]
        public async Task CanReadPropertyAttributes()
        {
            await MockHelpers.LoadMockGeneratorAsync(compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var props = new[]
            {
                InputFactory.Property("Prop1", InputPrimitiveType.String)
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);
            var customCodeView = modelTypeProvider.CustomCodeView;

            Assert.IsNotNull(customCodeView);
            Assert.AreEqual(1, customCodeView!.Properties.Count);

            var customProperty = customCodeView.Properties[0];
            Assert.AreEqual("Prop1", customProperty.Name);

            // Verify that attributes from custom code are populated, including a custom non-system attribute
            Assert.AreEqual(3, customProperty.Attributes.Count);

            // Validate [Obsolete("This property is now deprecated.", DiagnosticId = "OBS001")] - type, arguments, and positional arguments
            var obsoleteAttr = customProperty.Attributes.Single(a => new CSharpType(typeof(ObsoleteAttribute)).Equals(a.Type));
            Assert.AreEqual(1, obsoleteAttr.Arguments.Count);
            Assert.AreEqual(1, obsoleteAttr.PositionalArguments.Count);
            Assert.AreEqual("DiagnosticId", obsoleteAttr.PositionalArguments[0].Key);

            // Validate [EditorBrowsable(EditorBrowsableState.Never)] - type and arguments
            var editorBrowsableAttr = customProperty.Attributes.Single(a => new CSharpType(typeof(System.ComponentModel.EditorBrowsableAttribute)).Equals(a.Type));
            Assert.AreEqual(1, editorBrowsableAttr.Arguments.Count);

            // Validate [Custom("custom message")] - custom non-system attribute does not throw
            var customAttr = customProperty.Attributes.Single(a => a.Type.Name == "CustomAttribute");
            Assert.AreEqual(1, customAttr.Arguments.Count);

            // Verify that field attributes from custom code are populated
            var customField = customCodeView.Fields.Single(f => f.Name == "_customField");
            Assert.AreEqual(1, customField.Attributes.Count);
            var fieldObsoleteAttr = customField.Attributes.Single(a => new CSharpType(typeof(ObsoleteAttribute)).Equals(a.Type));
            Assert.AreEqual(1, fieldObsoleteAttr.Arguments.Count);
        }

        [Test]
        public async Task CanReadCustomCodeAttributeFromRegisteredProvider()
        {
            // A derived generator contributes a generator-specific custom-code attribute via the extension point.
            var customAttributeProvider = new TestCustomCodeAttributeDefinition();
            var generator = new TestGenerator();
            generator.AddCustomCodeAttributeProviderForTest(customAttributeProvider);
            CollectionAssert.Contains(generator.CustomCodeAttributeProviders, customAttributeProvider);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () =>
                {
                    var compilation = await Helpers.GetCompilationFromDirectoryAsync();
                    // Mirror CSharpGen: the contributed attribute definition is emitted into the custom-code
                    // compilation so that custom code referencing it compiles and can be parsed.
                    return compilation.AddSyntaxTrees(GeneratedCodeWorkspace.GetTree(customAttributeProvider));
                });

            var inputModel = InputFactory.Model("mockInputModel");
            var modelProvider = new ModelProvider(inputModel);
            var customCodeView = modelProvider.CustomCodeView;

            Assert.IsNotNull(customCodeView);

            // Validate that the parsed type registers the custom-code attribute contributed by the provider.
            var customAttr = customCodeView!.Attributes.Single(a => a.Type.Name == "CodeGenCustomAttribute");
            Assert.AreEqual(AttributeNamespace, customAttr.Type.Namespace);
            Assert.AreEqual(1, customAttr.Arguments.Count);
        }

        private const string AttributeNamespace = TestCustomCodeAttributeDefinition.AttributeNamespace;

        private static CSharpType CreateSystemCSharpType(string name, string ns)
            => new(name, ns, isValueType: false, isNullable: false, declaringType: null,
                args: Array.Empty<CSharpType>(), isPublic: true, isStruct: false);

        private class TestNameVisitor : NameVisitor
        {
            public TypeProvider? InvokeVisit(TypeProvider type)
            {
                return base.VisitType(type);
            }
        }
    }
}
