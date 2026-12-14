// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using System.Threading.Tasks;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.MrwSerializationTypeDefinitions
{
    public class CustomGetterOnlyPropertySerializationTests
    {
        [Test]
        public async Task CustomNonAutoGetterOnlyProperty_ExcludedFromDeserializerVariablesAndCtorCall()
        {
            var inputModel = InputFactory.Model(
                "OrganizationData",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isReadOnly: true),
                    InputFactory.Property("organizationName", InputPrimitiveType.String, isReadOnly: true, isHttpMetadata: true, serializedName: "name"),
                    InputFactory.Property("jsonAlias", InputPrimitiveType.String, isReadOnly: true, isHttpMetadata: false),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class OrganizationData
                    {
                        public string OrganizationName => Name;
                        public string JsonAlias => Name;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("OrganizationData.cs", customSource)]));

            var model = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "OrganizationData");
            var serialization = model.SerializationProviders.Single();
            var generatedSerialization = new TypeProviderWriter(serialization).Write().Content;

            Assert.That(generatedSerialization, Does.Not.Contain("organizationName"));
            Assert.That(generatedSerialization, Does.Not.Contain("string jsonAlias"));
            Assert.That(generatedSerialization, Does.Contain("if (prop.NameEquals(\"jsonAlias\"u8))"));
            Assert.That(generatedSerialization, Does.Contain("return new global::Sample.Models.OrganizationData(name, additionalBinaryDataProperties);"));
        }

        [Test]
        public async Task CustomNonAutoGetterOnlyXmlProperty_WrittenInXmlModelWriteCoreButOmittedFromDeserializer()
        {
            var xmlAliasProp = new InputModelProperty(
                name: "xmlAlias",
                summary: null,
                doc: "XML alias",
                type: InputPrimitiveType.String,
                isRequired: false,
                isReadOnly: false,
                isApiVersion: false,
                defaultValue: null,
                isHttpMetadata: false,
                access: null,
                isDiscriminator: false,
                serializedName: "xmlAlias",
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("xmlAlias", null, null, null, null, null)));

            var nameProp = new InputModelProperty(
                name: "name",
                summary: null,
                doc: "Name",
                type: InputPrimitiveType.String,
                isRequired: true,
                isReadOnly: false,
                isApiVersion: false,
                defaultValue: null,
                isHttpMetadata: false,
                access: null,
                isDiscriminator: false,
                serializedName: "name",
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("name", null, null, null, null, null)));

            var inputModel = InputFactory.Model(
                "XmlAliasedModel",
                properties: [xmlAliasProp, nameProp],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("XmlAliasedModel", null, null, null, null, null)));

            var customSource = """
                namespace Sample.Models
                {
                    public partial class XmlAliasedModel
                    {
                        public string XmlAlias => Name;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("XmlAliasedModel.cs", customSource)]));

            var model = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "XmlAliasedModel");
            var serialization = model.SerializationProviders.Single();
            var generatedSerialization = new TypeProviderWriter(serialization).Write().Content;

            var xmlAliasIndex = generatedSerialization.IndexOf("writer.WriteStartElement(\"xmlAlias\")", System.StringComparison.Ordinal);
            var nameIndex = generatedSerialization.IndexOf("writer.WriteStartElement(\"name\")", System.StringComparison.Ordinal);
            Assert.That(xmlAliasIndex, Is.GreaterThan(-1));
            Assert.That(nameIndex, Is.GreaterThan(xmlAliasIndex), "Computed XML element must preserve its canonical/spec order before 'name'.");
            Assert.That(generatedSerialization, Does.Contain("writer.WriteValue(XmlAlias)"));
            Assert.That(generatedSerialization, Does.Not.Contain("string xmlAlias = default;"));
        }

        [Test]
        public async Task SpreadModelWithCustomComputedGetter_GeneratesConvenienceMethodWithoutThrowing()
        {
            var nameProp = InputFactory.Property("name", InputPrimitiveType.String, isRequired: true);
            var aliasProp = InputFactory.Property("alias", InputPrimitiveType.String, isRequired: true);
            var spreadModel = InputFactory.Model(
                "SpreadRequest",
                properties: [nameProp, aliasProp],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Spread | InputModelTypeUsage.Json);

            var bodyParam = InputFactory.BodyParameter("body", spreadModel, isRequired: true, scope: InputParameterScope.Spread);
            var nameMethodParam = InputFactory.MethodParameter("name", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Body, serializedName: "name");
            var operation = InputFactory.Operation(
                "create",
                parameters: [bodyParam],
                responses: [InputFactory.OperationResponse(statusCodes: [200])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "create",
                operation,
                parameters: [nameMethodParam]);
            var client = InputFactory.Client("SpreadClient", methods: [serviceMethod]);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class SpreadRequest
                    {
                        public string Alias => Name;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [spreadModel],
                clients: () => [client],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("SpreadRequest.cs", customSource)]));

            var clientProvider = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().Single(t => t.Name == "SpreadClient");
            var clientCode = new TypeProviderWriter(clientProvider).Write().Content;

            Assert.That(clientCode, Does.Contain("new global::Sample.Models.SpreadRequest(name, default)"));
        }

        [Test]
        public async Task XmlSerialization_DeduplicatesBaseNonAssignableCustomXmlProperty()
        {
            var baseTag = new InputModelProperty(
                name: "tag",
                summary: null,
                doc: "Tag",
                type: InputPrimitiveType.String,
                isRequired: false,
                isReadOnly: false,
                isApiVersion: false,
                defaultValue: null,
                isHttpMetadata: false,
                access: null,
                isDiscriminator: false,
                serializedName: "tag",
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("tag", null, null, null, null, null)));
            var derivedTag = new InputModelProperty(
                name: "tag",
                summary: null,
                doc: "Tag",
                type: InputPrimitiveType.String,
                isRequired: false,
                isReadOnly: false,
                isApiVersion: false,
                defaultValue: null,
                isHttpMetadata: false,
                access: null,
                isDiscriminator: false,
                serializedName: "tag",
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("tag", null, null, null, null, null)));
            var derivedName = new InputModelProperty(
                name: "name",
                summary: null,
                doc: "Name",
                type: InputPrimitiveType.String,
                isRequired: true,
                isReadOnly: false,
                isApiVersion: false,
                defaultValue: null,
                isHttpMetadata: false,
                access: null,
                isDiscriminator: false,
                serializedName: "name",
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("name", null, null, null, null, null)));

            var derivedModel = InputFactory.Model(
                "DerivedXmlShadow",
                properties: [derivedTag, derivedName],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("DerivedXmlShadow", null, null, null, null, null)));

            var baseModel = InputFactory.Model(
                "BaseXmlShadow",
                properties: [baseTag],
                derivedModels: [derivedModel],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                serializationOptions: new InputSerializationOptions(xml: new InputXmlSerializationOptions("BaseXmlShadow", null, null, null, null, null)));

            var customSource = """
                namespace Sample.Models
                {
                    public partial class BaseXmlShadow
                    {
                        public string Tag => "base";
                    }

                    public partial class DerivedXmlShadow
                    {
                        public new string Tag => "derived";
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [baseModel, derivedModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("XmlShadow.cs", customSource)]));

            var baseProvider = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ModelProvider>().Single(t => t.Name == "BaseXmlShadow");
            var baseSerializationCode = new TypeProviderWriter(baseProvider.SerializationProviders.Single()).Write().Content;
            var derivedProvider = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ModelProvider>().Single(t => t.Name == "DerivedXmlShadow");
            var derivedSerializationCode = new TypeProviderWriter(derivedProvider.SerializationProviders.Single()).Write().Content;

            Assert.That(baseSerializationCode, Does.Contain("writer.WriteStartElement(\"tag\")"));
            Assert.That(derivedSerializationCode, Does.Contain("base.XmlModelWriteCore(writer, options);"));
            Assert.That(derivedSerializationCode, Does.Not.Contain("writer.WriteStartElement(\"tag\")"),
                $"Derived XmlModelWriteCore must not re-emit <tag> already written by BaseXmlShadow:\n{derivedSerializationCode}");
        }
    }
}
