// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore DBOS IPDBOSIP IPHTTP IPECDH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.SourceInput;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Microsoft.TypeSpec.Generator.Utilities;
using Moq;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Providers.ModelProviders
{
    public class ModelProviderTests
    {
        string? _projectDir = null;

        [SetUp]
        public void Setup()
        {
            MockHelpers.LoadMockGenerator();
        }

        [Test]
        public void TestBuildDescription_SkipsDerivedClassesTextWhenNoPublicDerivedModels()
        {
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var internalDerived = InputFactory.Model("InternalDerived", access: "internal");
            var baseModel = InputFactory.Model(
                "BaseModel",
                properties: [discriminator],
                derivedModels: [internalDerived],
                discriminatorProperty: discriminator);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, internalDerived]);

            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseModel);

            Assert.IsNotNull(provider);
            Assert.AreEqual("BaseModel description", provider!.Description.ToString());
        }

        [TestCase(false)]
        [TestCase(true)]
        [SetCulture("en-US")]
        public void DerivedModelsAreSortedAndDeduplicated(bool reverseInputOrder)
        {
            var cat = InputFactory.Model("Cat");
            var zebra = InputFactory.Model("Zebra");
            var antelope = InputFactory.Model("antelope", isExactName: true);
            InputModelType[] subtypes = [zebra, cat];
            InputModelType[] derivedModels = [antelope, cat];
            if (reverseInputOrder)
            {
                Array.Reverse(subtypes);
                Array.Reverse(derivedModels);
            }

            var inputModel = InputFactory.Model(
                "Animal",
                discriminatedModels: subtypes.ToDictionary(m => m.Name),
                derivedModels: derivedModels);
            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.IsNotNull(model);
            Assert.AreEqual(new[] { "Cat", "Zebra", "antelope" }, model!.DerivedModels.Select(m => m.Name));
        }

        [Test]
        public void TestBuildProperties_ValidateInheritHierarchyWithOverride()
        {
            var baseProp1 = InputFactory.Property("prop1", InputPrimitiveType.String);
            var baseModel = InputFactory.Model("baseModel", properties: [baseProp1]);
            var derivedModel1 = InputFactory.Model("derivedModel1", baseModel: baseModel);
            var derivedProp1 = InputFactory.Property("prop1", new InputPrimitiveType(InputPrimitiveTypeKind.String, "string", "TypeSpec.string"));
            var derivedModel2 = InputFactory.Model("derivedModel2", properties: [derivedProp1], baseModel: derivedModel1);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, derivedModel1, derivedModel2]);
            var derivedModel2Provider = new ModelProvider(derivedModel2);
            Assert.AreEqual(1, derivedModel2Provider.Properties.Count);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Override, derivedModel2Provider.Properties[0].Modifiers);
        }

        [Test]
        public void TestBuildProperties_ValidateInheritHierarchyWithNew()
        {
            var stringProp1 = InputFactory.Property("prop1", InputPrimitiveType.String);
            var baseModel = InputFactory.Model("baseModel", properties: [stringProp1]);
            var derivedModel1 = InputFactory.Model("derivedModel1", baseModel: baseModel);
            var intProp1 = InputFactory.Property("prop1", InputPrimitiveType.Int32);
            var derivedModel2 = InputFactory.Model("derivedModel2", properties: [intProp1], baseModel: derivedModel1);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, derivedModel1, derivedModel2]);

            var derivedModel2Provider = new ModelProvider(derivedModel2);
            Assert.AreEqual(1, derivedModel2Provider.Properties.Count);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.New, derivedModel2Provider.Properties[0].Modifiers);
            var baseModelProvider = new ModelProvider(baseModel);
            var prop1Field = baseModelProvider.Fields.FirstOrDefault(f => f.Name == "_prop1");
            Assert.NotNull(prop1Field);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Protected, prop1Field!.Modifiers);
        }

        [TestCase("IpAddress", false, "IPAddress")]
        [TestCase("IoStream", false, "IOStream")]
        [TestCase("HTTPClient", false, "HttpClient")]
        [TestCase("AESKey", false, "AesKey")]
        [TestCase("ECDSAKey", false, "ECDsaKey")]
        [TestCase("ECDHKey", false, "ECDiffieHellmanKey")]
        [TestCase("ResourceID", false, "ResourceId")]
        [TestCase("VMName", false, "VmName")]
        [TestCase("CosmosDbAccount", false, "CosmosDBAccount")]
        [TestCase("OsProfile", false, "OSProfile")]
        [TestCase("IpDbOsIpAddressDb", false, "IPDBOSIPAddressDB")]
        [TestCase("IPAddressCosmosDBOSProfile", false, "IPAddressCosmosDBOSProfile")]
        [TestCase("Ipv4AddressIpv6", false, "IPv4AddressIPv6")]
        [TestCase("IpV4AddressIpV6", false, "IPv4AddressIPv6")]
        [TestCase("Ipv4address", false, "Ipv4address")]
        [TestCase("Ipv42Address", false, "Ipv42Address")]
        [TestCase("IPV4AddressIPV6", false, "IPV4AddressIPV6")]
        [TestCase("OsloIpsumOsmosisDbz", false, "OsloIpsumOsmosisDbz")]
        [TestCase("IpAddress", true, "IpAddress")]
        [TestCase("HTTPClient", true, "HTTPClient")]
        [TestCase("AESKey", true, "AESKey")]
        [TestCase("ECDSAKey", true, "ECDSAKey")]
        [TestCase("ECDHKey", true, "ECDHKey")]
        public void TestBuildName_NormalizesAcronymCasing(string inputName, bool isExactName, string expectedName)
        {
            var inputModel = InputFactory.Model(inputName, isExactName: isExactName);

            var modelProvider = new ModelProvider(inputModel);

            Assert.AreEqual(expectedName, modelProvider.Name);
        }

        [TestCase("HTTPModel", "IoStream")]
        [TestCase("ECDHModel", "AESKey")]
        [TestCase("ECDSAModel", "ECDHKey")]
        public void InternalModelPreservesAcronymCasing(string name, string propertyName)
        {
            var input = InputFactory.Model(name, access: "internal",
                properties: [InputFactory.Property(propertyName, InputPrimitiveType.String)]);
            var model = new ModelProvider(input);

            Assert.AreEqual(name, model.Name);
            Assert.AreEqual(propertyName, model.Properties.Single().Name);
        }

        [Test]
        public async Task InternalPartialPreservesEffectivePropertyScope()
        {
            Microsoft.CodeAnalysis.Compilation? compilation = null;
            var dateTime = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime",
                "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var input = InputFactory.Model("HTTPModel", properties:
            [
                InputFactory.Property("IoStream", InputPrimitiveType.String, wireName: "stream"),
                InputFactory.Property("StartTime", dateTime, wireName: "startTime"),
                InputFactory.Property("IpAddress", InputPrimitiveType.String, wireName: "address")
            ]);
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [input],
                compilation: async () => compilation = await Helpers.GetCompilationFromDirectoryAsync());
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;
            var output = new TypeProviderWriter(provider).Write().Content;

            Assert.AreNotEqual("internal", input.Access);
            Assert.IsTrue(provider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Internal));
            CollectionAssert.AreEqual(new[] { "IoStream", "StartsOn", "IPAddress" }, provider.Properties.Select(property => property.Name));
            CollectionAssert.AreEqual(new[] { "stream", "startTime", "address" }, provider.Properties.Select(property => property.WireInfo!.SerializedName));
            var sourceTrees = compilation!.SyntaxTrees.Where(tree =>
                System.IO.Path.GetFileName(tree.FilePath).StartsWith("CodeGen", StringComparison.Ordinal) ||
                tree.FilePath.EndsWith("HTTPModel.cs", StringComparison.Ordinal)).ToArray();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
                .Select(path => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(path));
            var complete = compilation.RemoveAllSyntaxTrees().WithReferences(references).AddSyntaxTrees(sourceTrees)
                .AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(output));
            Assert.IsEmpty(complete.GetDiagnostics().Where(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()));
        }

        [Test]
        public void ModelCorrectionReservesUnchangedPropertyIdentities()
        {
            var input = InputFactory.Model("HTTPClient", properties:
            [
                InputFactory.Property("HttpClient", InputPrimitiveType.String),
                InputFactory.Property("HttpClientProperty", InputPrimitiveType.String)
            ]);
            var model = new ModelProvider(input);

            Assert.AreEqual("HTTPClient", model.Name);
            CollectionAssert.AreEqual(new[] { "HttpClient", "HttpClientProperty" }, model.Properties.Select(property => property.Name));
            var output = new TypeProviderWriter(model).Write().Content;
            StringAssert.Contains("string HttpClient ", output);
            StringAssert.Contains("string HttpClientProperty ", output);
        }

        [Test]
        public void ModelFallbackReservesOwnPropertyNames([Values(false, true)] bool reverseOrder,
            [Values(false, true)] bool suffixSibling)
        {
            List<InputModelProperty> properties =
            [
                InputFactory.Property("IORequest", InputPrimitiveType.String)
            ];
            if (suffixSibling)
            {
                properties.Add(InputFactory.Property("IORequestProperty", InputPrimitiveType.String));
            }
            var request = InputFactory.Model("IoRequest", properties: properties);
            var content = InputFactory.Model("IoContent");
            MockHelpers.LoadMockGenerator(inputModelTypes: reverseOrder ? [content, request] : [request, content]);
            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(request)!;

            Assert.AreEqual(suffixSibling ? "IORequest1" : "IORequest", model.Name);
            CollectionAssert.AreEqual(suffixSibling ? new[] { "IORequest", "IORequestProperty" } : ["IORequestProperty"],
                model.Properties.Select(property => property.Name));
            Assert.AreEqual(properties.Count, model.Properties.Select(property => property.Name).Distinct().Count());
            Assert.IsNotEmpty(new TypeProviderWriter(model).Write().Content);
        }

        [Test]
        public void AutomaticEnclosingBackoffRemainsCollisionRenamable([Values(false, true)] bool reverseOrder)
        {
            var request = InputFactory.Model("IoRequest", properties: [InputFactory.Property("IOContent", InputPrimitiveType.String)]);
            var content = InputFactory.Model("IoContent");
            MockHelpers.LoadMockGenerator(inputModelTypes: reverseOrder ? [content, request] : [request, content]);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var first = factory.CreateModel(request)!;
            var second = factory.CreateModel(content)!;

            Assert.AreEqual("IORequest", first.Name);
            Assert.IsFalse(string.Equals(first.RelativeFilePath, second.RelativeFilePath, StringComparison.OrdinalIgnoreCase));
            Assert.AreNotEqual(first.Type, second.Type);
            Assert.AreSame(first, factory.CSharpTypeMap[first.Type]);
            Assert.AreSame(second, factory.CSharpTypeMap[second.Type]);
        }

        [Test]
        public void InheritedPropertyCorrectionsPreserveInputIdentity([Values(false, true)] bool genuineOverride)
        {
            var baseProperty = InputFactory.Property("sourceECDiffieHellmanKey", InputPrimitiveType.String,
                isRequired: true, wireName: "base");
            var baseInput = InputFactory.Model("BaseModel", properties: [baseProperty], usage: InputModelTypeUsage.Input);
            var derivedProperty = InputFactory.Property(genuineOverride ? baseProperty.Name : "sourceECDHKey",
                InputPrimitiveType.String, isRequired: true, wireName: genuineOverride ? "base" : "derived");
            var derivedInput = InputFactory.Model("DerivedModel", baseModel: baseInput,
                properties: [derivedProperty], usage: InputModelTypeUsage.Input);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseInput, derivedInput]);
            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInput)!;
            var output = new TypeProviderWriter(model).Write().Content;
            var parameters = model.FullConstructor.Signature.Parameters;

            Assert.AreEqual(parameters.Count, parameters.Select(parameter => parameter.Name).Distinct().Count());
            if (!genuineOverride)
            {
                Assert.AreEqual("SourceECDHKey", model.Properties.Single(property => property.InputProperty == derivedProperty).Name);
                CollectionAssert.IsSubsetOf(new[] { "sourceECDiffieHellmanKey", "sourceECDHKey" }, parameters.Select(parameter => parameter.Name));
            }
            Assert.IsNotEmpty(output);
        }

        [TestCase("inherited")]
        [TestCase("override")]
        [TestCase("distinct")]
        public void InheritedDateProjectionPreservesInputIdentity(string declaration)
        {
            var dateTime = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime",
                "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var createdDate = InputFactory.Property("createdDate", dateTime, wireName: "createdDate");
            var baseInput = InputFactory.Model("IssueBase", properties: [createdDate]);
            List<InputModelProperty> properties = [InputFactory.Property("title", InputPrimitiveType.String)];
            if (declaration != "inherited")
            {
                properties.Add(InputFactory.Property(declaration == "override" ? "createdDate" : "createdAt",
                    dateTime, wireName: declaration == "override" ? "createdDate" : "otherDate"));
            }
            var derivedInput = InputFactory.Model("Issue", baseModel: baseInput, properties: properties);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseInput, derivedInput],
                createModelCore: input => new InheritedProjectionModelProvider(input));
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var baseProvider = factory.CreateModel(baseInput)!;
            var derived = factory.CreateModel(derivedInput)!;
            var inherited = baseProvider.Properties.Single();
            var output = new TypeProviderWriter(derived).Write().Content;

            Assert.AreEqual("CreatedOn", inherited.Name);
            Assert.IsNull(inherited.InputProperty);
            Assert.AreEqual("createdDate", inherited.WireInfo!.SerializedName);
            CollectionAssert.AreEqual(
                declaration == "distinct" ? new[] { "Title", "CreatedAt" } : ["Title"],
                derived.Properties.Select(property => property.Name));
            Assert.IsFalse(derived.Properties.Any(property => property.WireInfo?.SerializedName == "createdDate"));
            StringAssert.DoesNotContain("CreatedDate", output);
            Assert.AreEqual(baseProvider.Type, derived.BaseType);
            StringAssert.Contains("IssueBase", output);
            if (declaration == "distinct")
            {
                Assert.AreEqual("otherDate", derived.Properties.Single(property => property.Name == "CreatedAt").WireInfo!.SerializedName);
            }
            Assert.AreSame(createdDate, baseInput.Properties.Single());
            Assert.AreEqual(declaration == "inherited" ? 1 : 2, derivedInput.Properties.Count);
        }

        [TestCase("expiryTime", "ExpiryOn", true)]
        [TestCase("firewallPublicIpAddress", "FirewallPublicIPAddress", false)]
        public void InheritedProjectionPreservesLegacyNames(string inputName, string expectedName, bool date)
        {
            InputType type = date
                ? new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String)
                : InputPrimitiveType.String;
            var property = InputFactory.Property(inputName, type, wireName: inputName);
            var baseInput = InputFactory.Model("BaseModel", properties: [property]);
            var derivedInput = InputFactory.Model("DerivedModel", baseModel: baseInput,
                properties: [InputFactory.Property("title", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseInput, derivedInput],
                createModelCore: input => new InheritedProjectionModelProvider(input));
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var baseProvider = factory.CreateModel(baseInput)!;
            var derived = factory.CreateModel(derivedInput)!;

            Assert.AreEqual(expectedName, baseProvider.Properties.Single().Name);
            Assert.AreEqual(inputName, baseProvider.Properties.Single().WireInfo!.SerializedName);
            CollectionAssert.AreEqual(new[] { "Title" }, derived.Properties.Select(member => member.Name));
            Assert.IsNotEmpty(new TypeProviderWriter(derived).Write().Content);
        }

        // Downstream providers can project inherited inputs again and keep their own metadata instead of InputProperty.
        private sealed class InheritedProjectionModelProvider : ModelProvider
        {
            private readonly InputModelType _input;

            public InheritedProjectionModelProvider(InputModelType input) : base(input) => _input = input;

            protected internal override PropertyProvider[] BuildProperties()
            {
                var inherited = BaseModelProvider?.CanonicalView.Properties.ToDictionary(property => property.Name)
                    ?? new Dictionary<string, PropertyProvider>();
                var result = new List<PropertyProvider>();
                for (var model = _input; model is not null; model = model.BaseModel)
                {
                    foreach (var property in model.Properties)
                    {
                        var projection = new PropertyProvider(property, this);
                        if (inherited.TryGetValue(projection.Name, out var existing) &&
                            existing.WireInfo?.SerializedName == projection.WireInfo?.SerializedName)
                        {
                            continue;
                        }
                        result.Add(new PropertyProvider(projection.Description, projection.Modifiers, projection.Type,
                            projection.Name, projection.Body, this, wireInfo: projection.WireInfo));
                    }
                }
                return result.DistinctBy(property => property.Name).ToArray();
            }
        }

        [Test]
        public async Task CanonicalDirectInputOwnsMappedSuffix([Values(false, true)] bool reverseOrder)
        {
            var request = InputFactory.Model("IoRequest");
            var content = InputFactory.Model("IoContent");
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: reverseOrder ? [content, request] : [request, content],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var first = factory.CreateModel(request)!;
            var second = factory.CreateModel(content)!;

            Assert.AreNotEqual(first.Type, second.Type);
            Assert.IsNull(first.CustomCodeView);
            Assert.IsNotNull(second.CustomCodeView);
            Assert.AreSame(first, factory.CSharpTypeMap[first.Type]);
            Assert.AreSame(second, factory.CSharpTypeMap[second.Type]);
        }

        [Test]
        public async Task LiteralLegacyInputOwnsMappedSuffix([Values(false, true)] bool reverseOrder)
        {
            var request = InputFactory.Model("IoRequest", properties:
                [InputFactory.Property("requestValue", InputPrimitiveType.String, isRequired: true)]);
            var content = InputFactory.Model("IoContent", properties:
                [InputFactory.Property("contentValue", InputPrimitiveType.String, isRequired: true)]);
            Compilation? customization = null;
            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: reverseOrder ? [content, request] : [request, content],
                compilation: async () => customization = await Helpers.GetCompilationFromDirectoryAsync());
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var first = factory.CreateModel(request)!;
            var second = factory.CreateModel(content)!;
            var output = new TypeProvider[] { first, second, new ArgumentDefinition() }
                .Select(provider => new TypeProviderWriter(provider).Write()).ToArray();
            CollectionAssert.AllItemsAreUnique(output.Select(file => file.Name).ToArray());
            var sourceTrees = customization!.SyntaxTrees.Where(tree =>
                Path.GetFileName(tree.FilePath).StartsWith("CodeGen", StringComparison.Ordinal) ||
                tree.FilePath.EndsWith("MappedContent.cs", StringComparison.Ordinal));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = customization.RemoveAllSyntaxTrees().WithReferences(references).AddSyntaxTrees(sourceTrees)
                .AddSyntaxTrees(output.Select(file => Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(file.Content, path: file.Name)));
            using var stream = new MemoryStream();
            var emitted = compilation.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var assembly = System.Reflection.Assembly.Load(stream.ToArray());
            var firstType = assembly.GetType("Sample.Models.IoRequest")!;
            var secondType = assembly.GetType("Sample.Models.MappedContent")!;
            var firstValue = Activator.CreateInstance(firstType, "request-value");
            var secondValue = Activator.CreateInstance(secondType, "content-value");

            Assert.AreEqual("IoRequest", first.Name);
            Assert.IsNull(first.CustomCodeView);
            Assert.AreEqual("MappedContent", second.Name);
            Assert.IsNotNull(second.CustomCodeView);
            Assert.AreNotEqual(first.Type, second.Type);
            Assert.AreSame(first, factory.CSharpTypeMap[first.Type]);
            Assert.AreSame(second, factory.CSharpTypeMap[second.Type]);
            Assert.AreEqual("request-value", firstType.GetProperty("RequestValue")!.GetValue(firstValue));
            Assert.AreEqual("content-value", secondType.GetProperty("ContentValue")!.GetValue(secondValue));
        }

        [Test]
        public async Task AlgorithmNamesPreservePublishedContract(
            [Values("AESKey", "ECDSAKey", "ECDHKey")] string name)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var input = InputFactory.Model(name, @namespace: "Sample.Models", properties:
            [
                InputFactory.Property("SourceAESKey", InputPrimitiveType.String, wireName: "source_aes"),
                InputFactory.Property("SourceECDSAKey", InputPrimitiveType.String, wireName: "source_ecdsa"),
                InputFactory.Property("SourceECDHKey", InputPrimitiveType.String, wireName: "source_ecdh")
            ]);
            var model = new ModelProvider(input);
            model.EnsureBuilt();
            model.ProcessTypeForBackCompatibility();

            Assert.AreEqual(name, model.Name);
            Assert.IsNotNull(model.LastContractView);
            CollectionAssert.AreEqual(input.Properties.Select(p => p.Name), model.Properties.Select(p => p.Name));
            CollectionAssert.AreEqual(input.Properties.Select(p => p.SerializedName),
                model.Properties.Select(p => p.WireInfo!.SerializedName));
        }

        [TestCase("PublicIpHTTPAddress", "PublicIPHTTPAddress")]
        [TestCase("PublicIpECDHKey", "PublicIPECDHKey")]
        [TestCase("PublicIpHTTPRequest", "PublicIPHTTPContent")]
        public async Task LegacyAcronymSpellingPreservesPublishedTypesAndMembers(string inputName, string publishedName)
        {
            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var input = InputFactory.Model(inputName, @namespace: "Sample.Models", properties:
            [
                InputFactory.Property("PublicIpHTTPValue", InputPrimitiveType.String, wireName: "http"),
                InputFactory.Property("PublicIpECDHValue", InputPrimitiveType.String, wireName: "key")
            ]);
            var model = new ModelProvider(input);
            model.EnsureBuilt();
            model.ProcessTypeForBackCompatibility();

            Assert.AreEqual(publishedName, model.Name);
            Assert.IsNotNull(model.LastContractView);
            CollectionAssert.AreEqual(new[] { "PublicIPHTTPValue", "PublicIPECDHValue" },
                model.Properties.Select(property => property.Name));
            CollectionAssert.AreEqual(new[] { "http", "key" },
                model.Properties.Select(property => property.WireInfo!.SerializedName));
            StringAssert.Contains(publishedName, new TypeProviderWriter(model).Write().Content);
        }

        [TestCase("WidgetResponse", false, "WidgetResult")]
        [TestCase("Response", false, "Result")]
        [TestCase("widget_response", false, "WidgetResult")]
        [TestCase("IpResponse", false, "IPResult")]
        [TestCase("WidgetResponseResponse", false, "WidgetResponseResult")]
        [TestCase("WidgetResponse", true, "WidgetResponse")]
        [TestCase("IpResponse", true, "IpResponse")]
        [TestCase("WidgetResult", false, "WidgetResult")]
        [TestCase("ResponseWidget", false, "ResponseWidget")]
        [TestCase("WidgetResponses", false, "WidgetResponses")]
        [TestCase("Widgetresponse", false, "Widgetresponse")]
        public void TestBuildName_ResponseSuffix(string inputName, bool isExactName, string expectedName)
        {
            var inputModel = InputFactory.Model(
                inputName,
                isExactName: isExactName,
                properties: [InputFactory.Property("serviceResponse", InputPrimitiveType.String)]);
            var model = new ModelProvider(inputModel);

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreEqual($"{expectedName}.cs", Path.GetFileName(model.RelativeFilePath));
            Assert.AreEqual("ServiceResponse", model.Properties[0].Name);
        }

        [TestCase("WidgetRequest", false, "WidgetContent")]
        [TestCase("Request", false, "Content")]
        [TestCase("widget_request", false, "WidgetContent")]
        [TestCase("IpRequest", false, "IPContent")]
        [TestCase("WidgetRequestRequest", false, "WidgetRequestContent")]
        [TestCase("WidgetResponseRequest", false, "WidgetResponseContent")]
        [TestCase("WidgetRequestResponse", false, "WidgetRequestResult")]
        [TestCase("WidgetRequest", true, "WidgetRequest")]
        [TestCase("IpRequest", true, "IpRequest")]
        [TestCase("WidgetContent", false, "WidgetContent")]
        [TestCase("RequestWidget", false, "RequestWidget")]
        [TestCase("WidgetRequests", false, "WidgetRequests")]
        [TestCase("Widgetrequest", false, "Widgetrequest")]
        public void TestBuildName_RequestSuffix(string inputName, bool isExactName, string expectedName)
        {
            var inputModel = InputFactory.Model(
                inputName,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                isExactName: isExactName,
                properties: [InputFactory.Property("serviceRequest", InputPrimitiveType.String)]);
            var model = new ModelProvider(inputModel);

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreEqual(expectedName, model.Type.Name);
            Assert.AreEqual($"{expectedName}.cs", Path.GetFileName(model.RelativeFilePath));
            Assert.AreEqual("ServiceRequest", model.Properties[0].Name);
        }

        [TestCase(InputModelTypeUsage.Input, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Output, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Input | InputModelTypeUsage.Output, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Error | InputModelTypeUsage.Output, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Error | InputModelTypeUsage.Input, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Error | InputModelTypeUsage.Input | InputModelTypeUsage.Output, "WidgetContent")]
        [TestCase(InputModelTypeUsage.None, "WidgetContent")]
        public void TestBuildName_RequestSuffixAppliesToAllUsages(InputModelTypeUsage usage, string expectedName)
        {
            var inputModel = InputFactory.Model("WidgetRequest", usage: usage | InputModelTypeUsage.Json);
            var model = new ModelProvider(inputModel);

            Assert.AreEqual(expectedName, model.Name);
        }

        [TestCase(InputModelTypeUsage.Input, "IPContent")]
        [TestCase(InputModelTypeUsage.Output, "IPContent")]
        [TestCase(InputModelTypeUsage.Input | InputModelTypeUsage.Output, "IPContent")]
        public void TestBuildName_RequestSuffixUsagePreservesAcronymsAndProperties(InputModelTypeUsage usage, string expectedName)
        {
            var inputModel = InputFactory.Model("IpRequest",
                usage: usage | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("serviceRequest", InputPrimitiveType.String)]);
            var model = new ModelProvider(inputModel);

            Assert.AreEqual(expectedName, model.Type.Name);
            Assert.AreEqual($"{expectedName}.cs", Path.GetFileName(model.RelativeFilePath));
            Assert.AreEqual("ServiceRequest", model.Properties[0].Name);
        }

        [TestCase("WidgetRequest", "WidgetContent", false, false)]
        [TestCase("WidgetRequest", "WidgetContent", false, true)]
        [TestCase("WidgetRequest", "WidgetContent", true, false)]
        [TestCase("WidgetRequest", "WidgetContent", true, true)]
        [TestCase("WidgetResponse", "WidgetResult", false, false)]
        [TestCase("WidgetResponse", "WidgetResult", false, true)]
        [TestCase("IpRequest", "IPContent", false, false)]
        [TestCase("IpRequest", "IpContent", false, true)]
        [TestCase("IpResponse", "IPResult", false, true)]
        public void TestBuildName_ModelSuffixCollision(
            string inputName, string reservedName, bool exactReservedName, bool reverseOrder)
        {
            var inputModel = InputFactory.Model(inputName, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var reservedModel = InputFactory.Model(reservedName, isExactName: exactReservedName);
            var wrapper = InputFactory.Model("Wrapper", properties:
            [
                InputFactory.Property("request", inputModel),
                InputFactory.Property("content", reservedModel)
            ]);
            InputModelType[] models = reverseOrder
                ? [reservedModel, inputModel, wrapper]
                : [inputModel, reservedModel, wrapper];
            MockHelpers.LoadMockGenerator(inputModelTypes: models);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var providers = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().ToList();
            var model = factory.CreateModel(inputModel)!;
            var reserved = factory.CreateModel(reservedModel)!;
            var wrapperProvider = factory.CreateModel(wrapper)!;

            Assert.AreEqual(inputName.ToIdentifierName().NormalizeCSharpAcronyms(), model.Name);
            Assert.AreEqual(exactReservedName ? reservedName : reservedName.NormalizeCSharpAcronyms(), reserved.Name);
            Assert.AreEqual(providers.Count, providers.Select(p => p.RelativeFilePath).Distinct().Count());
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(reserved, factory.CSharpTypeMap[reserved.Type]);
            Assert.AreSame(model, factory.TypeProvidersByName[model.Name]);
            Assert.AreSame(reserved, factory.TypeProvidersByName[reserved.Name]);
            Assert.AreSame(model, factory.CSharpTypeMap[wrapperProvider.Properties[0].Type]);
            Assert.AreSame(reserved, factory.CSharpTypeMap[wrapperProvider.Properties[1].Type]);
        }

        [Test]
        public void AcronymModelCollisionsPreserveDeclarationIdentity(
            [Values(false, true)] bool reverseOrder, [Values(false, true)] bool exactCanonicalName,
            [Values(false, true)] bool caseOnly)
        {
            var first = InputFactory.Model(caseOnly ? "HTTPKey" : "ECDHKey");
            var second = InputFactory.Model(caseOnly ? "HttpKey" : "ECDiffieHellmanKey", isExactName: exactCanonicalName);
            var wrapper = InputFactory.Model("KeyPair", properties:
            [
                InputFactory.Property("first", first, wireName: "ecdh"),
                InputFactory.Property("second", second, wireName: "canonical")
            ]);
            MockHelpers.LoadMockGenerator(inputModelTypes: reverseOrder ? [second, first, wrapper] : [first, second, wrapper]);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var providers = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().ToArray();
            var firstProvider = factory.CreateModel(first)!;
            var secondProvider = factory.CreateModel(second)!;
            var wrapperProvider = factory.CreateModel(wrapper)!;

            Assert.AreEqual(caseOnly ? "HTTPKey1" : "ECDHKey", firstProvider.Name);
            Assert.AreEqual(second.Name, secondProvider.Name);
            Assert.AreEqual(providers.Length, providers.Select(provider => provider.RelativeFilePath)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.AreSame(firstProvider, factory.CSharpTypeMap[wrapperProvider.Properties[0].Type]);
            Assert.AreSame(secondProvider, factory.CSharpTypeMap[wrapperProvider.Properties[1].Type]);
            Assert.AreSame(firstProvider, factory.TypeProvidersByName[firstProvider.Name]);
            Assert.AreSame(secondProvider, factory.TypeProvidersByName[secondProvider.Name]);
            CollectionAssert.AreEqual(new[] { "ecdh", "canonical" },
                wrapperProvider.Properties.Select(property => property.WireInfo!.SerializedName));
            Assert.AreNotEqual(new TypeProviderWriter(firstProvider).Write().Name, new TypeProviderWriter(secondProvider).Write().Name);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AcronymModelCollisionDoesNotOverwriteEnum(bool exactEnumName)
        {
            var model = InputFactory.Model("ECDHKey");
            var inputEnum = InputFactory.StringEnum("ECDiffieHellmanKey", [("Value", "value")], isExactName: exactEnumName);
            var wrapper = InputFactory.Model("KeyPair", properties:
            [
                InputFactory.Property("model", model),
                InputFactory.Property("kind", inputEnum)
            ]);
            MockHelpers.LoadMockGenerator(inputModelTypes: [model, wrapper], inputEnumTypes: [inputEnum]);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            _ = CodeModelGenerator.Instance.OutputLibrary.TypeProviders;
            var modelProvider = factory.CreateModel(model)!;
            var enumProvider = factory.CreateEnum(inputEnum)!;
            var wrapperProvider = factory.CreateModel(wrapper)!;

            Assert.AreEqual("ECDHKey", modelProvider.Name);
            Assert.AreEqual("ECDiffieHellmanKey", enumProvider.Name);
            Assert.AreNotEqual(modelProvider.RelativeFilePath, enumProvider.RelativeFilePath);
            Assert.AreSame(modelProvider, factory.CSharpTypeMap[wrapperProvider.Properties[0].Type]);
            Assert.AreSame(enumProvider, factory.CSharpTypeMap[wrapperProvider.Properties[1].Type]);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TestBuildName_ModelSuffixCollisionPreservesCustomName(bool reverseOrder)
        {
            var inputModel = InputFactory.Model("WidgetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var customizedModel = InputFactory.Model("Gadget");
            InputModelType[] models = reverseOrder ? [customizedModel, inputModel] : [inputModel, customizedModel];
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: models,
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var customized = factory.CreateModel(customizedModel)!;

            Assert.AreEqual("WidgetRequest", model.Name);
            Assert.AreEqual("WidgetContent", customized.Name);
            Assert.IsNull(model.CustomCodeView);
            Assert.IsNotNull(customized.CustomCodeView);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(customized, factory.CSharpTypeMap[customized.Type]);
        }

        [TestCase("WidgetRequest", "WidgetContent", "WidgetRequest", false)]
        [TestCase("WidgetRequest", "WidgetContent", "WidgetRequest", true)]
        [TestCase("IpRequest", "IpContent", "IPRequest", false)]
        [TestCase("IpRequest", "IpContent", "IPRequest", true)]
        public async Task TestBuildName_ModelSuffixCollisionPreservesContractName(
            string inputName, string contractName, string expectedName, bool reverseOrder)
        {
            var inputModel = InputFactory.Model(inputName, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var shippedModel = InputFactory.Model(contractName);
            InputModelType[] models = reverseOrder ? [shippedModel, inputModel] : [inputModel, shippedModel];
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: models,
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var shipped = factory.CreateModel(shippedModel)!;

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreEqual(contractName, shipped.Name);
            Assert.IsNotNull(shipped.LastContractView);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(shipped, factory.CSharpTypeMap[shipped.Type]);
        }

        [Test]
        public void TestBuildName_ModelSuffixDoesNotCollideWithDistinctExactName()
        {
            var inputModel = InputFactory.Model("IpRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var exactModel = InputFactory.Model("IpContentModel", isExactName: true);
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel, exactModel]);
            var factory = CodeModelGenerator.Instance.TypeFactory;

            Assert.AreEqual("IPContent", factory.CreateModel(inputModel)!.Name);
            Assert.AreEqual("IpContentModel", factory.CreateModel(exactModel)!.Name);
        }

        [TestCase("Sample.Models")]
        [TestCase("Other.Models")]
        public void TestBuildName_ModelSuffixAvoidsCaseInsensitiveFileCollision(string reservedNamespace)
        {
            var inputModel = InputFactory.Model("IpRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var exactModel = InputFactory.Model("IpContent", @namespace: reservedNamespace, isExactName: true);
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel, exactModel]);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var exact = factory.CreateModel(exactModel)!;

            Assert.AreEqual("IPRequest", model.Name);
            Assert.AreEqual("IpContent", exact.Name);
            Assert.IsFalse(string.Equals(model.RelativeFilePath, exact.RelativeFilePath, StringComparison.OrdinalIgnoreCase));
        }

        [TestCase("WidgetRequest", "WidgetContent", false)]
        [TestCase("WidgetRequest", "WidgetContent", true)]
        [TestCase("WidgetResponse", "WidgetResult", false)]
        [TestCase("IpRequest", "IpContent", true)]
        public void TestBuildName_ModelSuffixReservesEnumNames(string modelName, string enumName, bool extensible)
        {
            var inputModel = InputFactory.Model(modelName, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputEnum = InputFactory.StringEnum(enumName, [("One", "one")], isExtensible: extensible);
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel], inputEnumTypes: [inputEnum]);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var enumProvider = factory.CreateEnum(inputEnum)!;

            Assert.AreEqual(modelName.NormalizeCSharpAcronyms(), model.Name);
            Assert.AreEqual(enumName.NormalizeCSharpAcronyms(), enumProvider.Name);
            Assert.IsFalse(string.Equals(model.RelativeFilePath, enumProvider.RelativeFilePath, StringComparison.OrdinalIgnoreCase));
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(enumProvider, factory.CSharpTypeMap[enumProvider.Type]);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestBuildName_ModelSuffixReservesUnknownDiscriminatorName(bool reverseOrder)
        {
            var inputModel = InputFactory.Model("UnknownPetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isDiscriminator: true);
            var baseModel = InputFactory.Model("PetContent", properties: [discriminator]);
            InputModelType[] models = reverseOrder ? [baseModel, inputModel] : [inputModel, baseModel];
            MockHelpers.LoadMockGenerator(inputModelTypes: models);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var providers = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().ToList();
            var model = factory.CreateModel(inputModel)!;
            var unknown = factory.CreateModel(baseModel.DiscriminatedSubtypes.Values.Single(m => m.IsUnknownDiscriminatorModel))!;

            Assert.AreEqual("UnknownPetRequest", model.Name);
            Assert.AreEqual("UnknownPetContent", unknown.Name);
            Assert.Contains(unknown, providers);
            Assert.AreEqual(providers.Count, providers.Select(p => p.RelativeFilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(unknown, factory.CSharpTypeMap[unknown.Type]);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TestBuildName_ModelSuffixCollisionPreservesMappedSuffixName(bool reverseOrder)
        {
            var inputModel = InputFactory.Model("WidgetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var customizedModel = InputFactory.Model("GadgetResponse");
            InputModelType[] models = reverseOrder ? [customizedModel, inputModel] : [inputModel, customizedModel];
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: models,
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var customized = factory.CreateModel(customizedModel)!;

            Assert.AreEqual("WidgetRequest", model.Name);
            Assert.AreEqual("WidgetContent", customized.Name);
            Assert.IsNull(model.CustomCodeView);
            Assert.IsNotNull(customized.CustomCodeView);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(customized, factory.CSharpTypeMap[customized.Type]);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TestBuildName_ModelSuffixMappingBelongsToOriginalInput(bool reverseOrder)
        {
            var inputModel = InputFactory.Model("WidgetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var mappedModel = InputFactory.Model("WidgetContent");
            InputModelType[] models = reverseOrder ? [mappedModel, inputModel] : [inputModel, mappedModel];
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: models,
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var mapped = factory.CreateModel(mappedModel)!;

            Assert.AreEqual("WidgetRequest", model.Name);
            Assert.AreEqual("CustomizedContent", mapped.Name);
            Assert.IsNull(model.CustomCodeView);
            Assert.IsNotNull(mapped.CustomCodeView);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(mapped, factory.CSharpTypeMap[mapped.Type]);
            Assert.AreNotEqual(model.RelativeFilePath, mapped.RelativeFilePath);
        }

        [Test]
        public void TestBuildName_ModelSuffixNamesAreCachedForLibrary()
        {
            var models = Enumerable.Range(0, 1000).Select(i => InputFactory.Model($"Widget{i}Request", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json)).ToArray();
            MockHelpers.LoadMockGenerator(inputModelTypes: models);
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var names = factory.ModelNames;

            Assert.AreEqual(models.Length, names.Count);
            Assert.IsEmpty(factory.CreatedModelProviders);
            foreach (var model in models)
            {
                var provider = factory.CreateModel(model)!;
                Assert.AreEqual($"{model.Name[..^"Request".Length]}Content", provider.Name);
                Assert.AreEqual(names[model], provider.Name);
                Assert.AreSame(names, factory.ModelNames);
            }
        }

        [Test]
        public void TestBuildName_ModelSuffixFallbackAvoidsReservedOriginalName()
        {
            var inputModel = InputFactory.Model("WidgetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var reserved = InputFactory.Model("WidgetContent", isExactName: true);
            var inputEnum = InputFactory.StringEnum("WidgetRequest", [("One", "one")]);
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel, reserved], inputEnumTypes: [inputEnum]);
            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            Assert.AreEqual("WidgetRequest1", model.Name);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TestBuildName_ModelSuffixFallbackAvoidsMappedInputName(bool reverseOrder)
        {
            var inputModel = InputFactory.Model("WidgetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var reserved = InputFactory.Model("WidgetContent", isExactName: true);
            var mappedModel = InputFactory.Model("WidgetRequest1");
            var inputEnum = InputFactory.StringEnum("WidgetRequest", [("One", "one")]);
            InputModelType[] models = reverseOrder ? [mappedModel, reserved, inputModel] : [inputModel, reserved, mappedModel];
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: models,
                inputEnumTypes: [inputEnum],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var factory = CodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(inputModel)!;
            var mapped = factory.CreateModel(mappedModel)!;

            Assert.AreEqual("WidgetRequest2", model.Name);
            Assert.AreEqual("CustomizedRequest", mapped.Name);
            Assert.IsNull(model.CustomCodeView);
            Assert.IsNotNull(mapped.CustomCodeView);
            Assert.AreNotEqual(model.RelativeFilePath, mapped.RelativeFilePath);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(mapped, factory.CSharpTypeMap[mapped.Type]);
        }

        [TestCase("ErrorResponse", false, "ErrorResponse")]
        [TestCase("ServiceErrorResponse", false, "ServiceErrorResponse")]
        [TestCase("IpResponse", false, "IPResponse")]
        [TestCase("IpResponse", true, "IpResponse")]
        public void TestBuildName_ErrorResponseSuffix(string inputName, bool isExactName, string expectedName)
        {
            var inputModel = InputFactory.Model(
                inputName,
                usage: InputModelTypeUsage.Error | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                isExactName: isExactName);
            var model = new ModelProvider(inputModel);

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreEqual($"{expectedName}.cs", Path.GetFileName(model.RelativeFilePath));
        }

        [TestCase("WidgetResponse", "WidgetResponse", false, false)]
        [TestCase("WidgetResponse", "WidgetResponse", true, false)]
        [TestCase("WidgetResponse", "WidgetResponse", false, true)]
        [TestCase("WidgetResponse", "WidgetResponse", true, true)]
        [TestCase("IpResponse", "IPResponse", false, false)]
        [TestCase("IpResponse", "IPResponse", true, false)]
        [TestCase("IpResponse", "IPResponse", false, true)]
        [TestCase("IpResponse", "IPResponse", true, true)]
        [TestCase("DbResponse", "DbResponse", false, false)]
        [TestCase("DbResponse", "DbResponse", true, false)]
        [TestCase("DbResponse", "DbResponse", false, true)]
        [TestCase("DbResponse", "DbResponse", true, true)]
        [TestCase("WidgetRequest", "WidgetRequest", false, false)]
        [TestCase("WidgetRequest", "WidgetRequest", true, false)]
        [TestCase("WidgetRequest", "WidgetRequest", false, true)]
        [TestCase("WidgetRequest", "WidgetRequest", true, true)]
        [TestCase("IpRequest", "IPRequest", false, false)]
        [TestCase("IpRequest", "IPRequest", true, false)]
        [TestCase("IpRequest", "IPRequest", false, true)]
        [TestCase("IpRequest", "IPRequest", true, true)]
        [TestCase("DbRequest", "DbRequest", false, false)]
        [TestCase("DbRequest", "DbRequest", true, false)]
        [TestCase("DbRequest", "DbRequest", false, true)]
        [TestCase("DbRequest", "DbRequest", true, true)]
        public async Task TestBuildName_ModelSuffixPreservesExistingName(
            string inputName, string expectedName, bool lastContract, bool updateNamespace)
        {
            var inputModel = InputFactory.Model(
                inputName, @namespace: updateNamespace ? "Sample" : "Sample.Models",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var compilation = await Helpers.GetCompilationFromDirectoryAsync();
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: lastContract ? null : () => Task.FromResult(compilation),
                lastContractCompilation: lastContract ? () => Task.FromResult(compilation) : null);
            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            if (updateNamespace)
            {
                Assert.That(model.Name, Does.EndWith(inputName.EndsWith("Request", StringComparison.Ordinal) ? "Content" : "Result"));
                model.Update(@namespace: "Sample.Models");
            }

            Assert.AreEqual(expectedName, model.Name);
            Assert.IsNotNull(lastContract ? model.LastContractView : model.CustomCodeView);
        }

        [TestCase("WidgetResponse", "CustomizedWidget", false)]
        [TestCase("WidgetResponse", "CustomizedWidget", true)]
        [TestCase("IpResponse", "CustomizedIP", false)]
        [TestCase("IpResponse", "CustomizedIP", true)]
        [TestCase("GadgetResponse", "CustomizedGadget", false)]
        [TestCase("WidgetRequest", "CustomizedRequest", false)]
        [TestCase("WidgetRequest", "CustomizedRequest", true)]
        [TestCase("IpRequest", "CustomizedIPRequest", false)]
        [TestCase("IpRequest", "CustomizedIPRequest", true)]
        [TestCase("GadgetRequest", "CustomizedGadgetRequest", false)]
        public async Task TestBuildName_ModelSuffixPreservesCustomName(
            string inputName, string expectedName, bool isError)
        {
            var inputModel = InputFactory.Model(inputName,
                usage: InputModelTypeUsage.Json |
                    (isError ? InputModelTypeUsage.Error | InputModelTypeUsage.Output : InputModelTypeUsage.Input));
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            Assert.AreEqual(expectedName, model.Name);
            Assert.IsNotNull(model.CustomCodeView);
        }

        [Test]
        public async Task TestBuildName_BackCompatTakesPrecedenceOverAcronymNormalization()
        {
            var inputModel = InputFactory.Model(
                "IpAddress",
                properties:
                [
                    InputFactory.Property("dbName", InputPrimitiveType.String),
                    InputFactory.Property("osProfile", InputPrimitiveType.String),
                    InputFactory.Property("IpAddress", InputPrimitiveType.String)
                ]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.IsNotNull(modelProvider);
            Assert.AreEqual("IpAddress", modelProvider!.Name);
            Assert.IsNotNull(modelProvider.Properties.SingleOrDefault(p => p.Name == "DbName"));
            Assert.IsNotNull(modelProvider.Properties.SingleOrDefault(p => p.Name == "OSProfile"));
            Assert.IsNotNull(modelProvider.Properties.SingleOrDefault(p => p.Name == "IpAddressProperty"));
        }

        [Test]
        public async Task TestBuildName_BackCompatTakesPrecedenceAfterNamespaceUpdate()
        {
            var inputModel = InputFactory.Model(
                "IpAddress",
                @namespace: "Sample",
                properties:
                [
                    InputFactory.Property("dbName", InputPrimitiveType.String),
                    InputFactory.Property("osProfile", InputPrimitiveType.String),
                    InputFactory.Property("IpAddress", InputPrimitiveType.String)
                ]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.IsNotNull(modelProvider);
            Assert.AreEqual("IPAddress", modelProvider!.Name);

            modelProvider.Update(@namespace: "Sample.Models");

            Assert.AreEqual("IpAddress", modelProvider.Name);
            Assert.IsNotNull(modelProvider.LastContractView);
            Assert.IsNotNull(modelProvider.Properties.SingleOrDefault(p => p.Name == "DbName"));
            Assert.IsNotNull(modelProvider.Properties.SingleOrDefault(p => p.Name == "OSProfile"));
            Assert.IsNotNull(modelProvider.Properties.SingleOrDefault(p => p.Name == "IpAddressProperty"));
        }

        // Validates that the property body's setter is correctly set based on the property type
        [TestCaseSource(nameof(BuildProperties_ValidatePropertySettersTestCases))]
        public void TestBuildProperties_ValidatePropertySetters(InputModelProperty inputModelProperty, CSharpType type, bool hasSetter)
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (inputType) => type);

            var props = new[]
            {
                inputModelProperty
            };

            var inputModel = InputFactory.Model("mockInputModel", properties: props);
            var modelTypeProvider = new ModelProvider(inputModel);
            var properties = modelTypeProvider.Properties;

            Assert.IsNotNull(properties);
            Assert.AreEqual(1, properties.Count);

            // validate the setter
            var prop1 = properties[0];
            Assert.IsNotNull(prop1);

            var autoPropertyBody = prop1.Body as AutoPropertyBody;
            Assert.IsNotNull(autoPropertyBody);
            Assert.AreEqual(hasSetter, autoPropertyBody?.HasSetter);
        }

        [Test]
        public void TestBuildProperties_WithAdditionalProperties()
        {
            var additionalProperties = InputPrimitiveType.String;
            var baseProperties = new List<InputModelProperty>
            {
                InputFactory.Property("prop1", InputPrimitiveType.String, isRequired: true),
            };
            var derivedProperties = new List<InputModelProperty>
            {
                InputFactory.Property("prop2", InputPrimitiveType.String, isRequired: true),
            };
            var inputDerived = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Input, properties: derivedProperties);
            var inputBase = InputFactory.Model(
                "baseModel",
                usage: InputModelTypeUsage.Input,
                properties: baseProperties,
                additionalProperties: additionalProperties);

            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputBase);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputDerived);

            Assert.NotNull(baseModel);
            Assert.NotNull(derivedModel);

            var baseModelProperties = baseModel!.Properties;

            Assert.IsNotNull(baseModelProperties);
            Assert.AreEqual(2, baseModelProperties.Count);

            var baseAdditionalPropertiesProp = baseModelProperties.FirstOrDefault(p => p.Name == "AdditionalProperties");
            Assert.IsNotNull(baseAdditionalPropertiesProp);
            Assert.AreEqual(new CSharpType(typeof(IDictionary<string, string>)), baseAdditionalPropertiesProp!.Type);

            var derivedModelProperties = derivedModel!.Properties;
            Assert.AreEqual(1, derivedModelProperties.Count);
        }

        [Test]
        public void TestBuildProperties_WithReadOnlyAdditionalProperties()
        {
            var additionalProperties = InputPrimitiveType.Any;

            var inputBase = InputFactory.Model(
                "baseModel",
                usage: InputModelTypeUsage.Output,
                properties: [],
                additionalProperties: additionalProperties);

            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputBase);

            Assert.NotNull(baseModel);

            var baseModelProperties = baseModel!.Properties;

            Assert.IsNotNull(baseModelProperties);
            Assert.AreEqual(1, baseModelProperties.Count);

            var baseAdditionalPropertiesProp = baseModelProperties.FirstOrDefault(p => p.Name == "AdditionalProperties");
            Assert.IsNotNull(baseAdditionalPropertiesProp);
            Assert.AreEqual(new CSharpType(typeof(IReadOnlyDictionary<string, BinaryData>)), baseAdditionalPropertiesProp!.Type);

            // validate the serialization ctor
            var serializationCtor = baseModel.FullConstructor;
            Assert.IsNotNull(serializationCtor);

            var parameters = serializationCtor.Signature.Parameters;
            Assert.AreEqual(1, parameters.Count);
            var parameter = parameters.First();
            Assert.AreEqual("additionalProperties", parameter.Name);
            Assert.IsTrue(parameter.Type.IsReadOnlyDictionary);

            var body = serializationCtor.BodyStatements!.ToDisplayString();
            Assert.IsTrue(body.Contains("_additionalBinaryDataProperties = new global::Sample.ChangeTrackingDictionary<string, global::System.BinaryData>(additionalProperties);"));
        }

        [Test]
        public void ValidateListParameterHandlingInConstructor()
        {
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String), isRequired: true),
            };

            var inputModel = InputFactory.Model(
                "model",
                usage: InputModelTypeUsage.Input,
                properties: properties);

            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.NotNull(model);
            Assert.IsNotNull(model);
            Assert.AreEqual(1, model!.Properties.Count);

            var fullCtor = model.Constructors.Last();
            Assert.IsTrue(fullCtor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            // the internal full ctor should use IList
            Assert.IsTrue(fullCtor.Signature.Parameters.First().Type.Equals(typeof(IList<string>)));

            var publicCtor = model.Constructors.First();
            Assert.IsTrue(publicCtor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            // the public ctor should use IEnumerable
            Assert.IsTrue(publicCtor.Signature.Parameters.First().Type.Equals(typeof(IEnumerable<string>)));
        }

        public static IEnumerable<TestCaseData> BuildProperties_ValidatePropertySettersTestCases
        {
            get
            {
                // list property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String)),
                    new CSharpType(typeof(IList<string>)),
                    false);
                // read only list property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String), isReadOnly: true),
                    new CSharpType(typeof(IReadOnlyList<string>)),
                    false);
                // nullable list property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String)),
                    new CSharpType(typeof(IList<string>), true),
                    true);
                // dictionary property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputFactory.Dictionary(InputPrimitiveType.String)),
                    new CSharpType(typeof(IDictionary<string, string>)),
                    false);
                // nullable dictionary property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputFactory.Dictionary(InputPrimitiveType.String)),
                    new CSharpType(typeof(IDictionary<string, string>), true),
                    true);
                // primitive type property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputPrimitiveType.String),
                    new CSharpType(typeof(string)),
                    true);
                // read only primitive type property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputPrimitiveType.String, isReadOnly: true),
                    new CSharpType(typeof(string)),
                    false);
                // readonlymemory property
                yield return new TestCaseData(
                    InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String)),
                    new CSharpType(typeof(ReadOnlyMemory<>)),
                    true);
            }
        }

        private CSharpType GetCSharpType(InputType type) => type switch
        {
            InputPrimitiveType primitiveType => primitiveType.Kind switch
            {
                InputPrimitiveTypeKind.String => typeof(string),
                InputPrimitiveTypeKind.Int32 => typeof(int),
                InputPrimitiveTypeKind.Unknown => typeof(BinaryData),
                _ => throw new ArgumentException("Unsupported input type.")
            },
            InputArrayType => typeof(IList<string>),
            InputDictionaryType => typeof(IDictionary<string, string>),
            _ => throw new ArgumentException("Unsupported input type.")
        };

        [Test]
        public void ConstructorRequirementsDoNotChangeWireRequirements()
        {
            var title = InputFactory.Property("title", InputPrimitiveType.String, isRequired: true);
            var state = InputFactory.Property("state", InputPrimitiveType.String, isRequired: true);
            state.Update(isRequiredInConstructor: false);
            var inputModel = InputFactory.Model("Resource", properties: [title, state], usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var provider = new ModelProvider(inputModel);
            var constructor = provider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public);

            CollectionAssert.AreEqual(new[] { "title" }, constructor.Signature.Parameters.Select(p => p.Name));
            CollectionAssert.AreEqual(new[] { "title", "state", "additionalBinaryDataProperties" }, provider.FullConstructor.Signature.Parameters.Select(p => p.Name));
            var stateProperty = provider.Properties.Single(p => p.Name == "State");
            Assert.IsTrue(stateProperty.WireInfo!.IsRequired);
            Assert.IsFalse(stateProperty.Type.IsNullable);
            Assert.IsTrue(stateProperty.Body.HasSetter);
            Assert.IsFalse(provider.Properties.Single(p => p.Name == "Title").Body.HasSetter);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public void PartialRequestAllowsEmptyConstructionAndInheritedSetters()
        {
            var baseProperty = InputFactory.Property("baseValue", InputPrimitiveType.String, isRequired: true);
            baseProperty.Update(isRequiredInConstructor: false);
            var property = InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true);
            property.Update(isRequiredInConstructor: false);
            var baseModel = InputFactory.Model("Base", properties: [baseProperty], usage: InputModelTypeUsage.Input);
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: baseModel, usage: InputModelTypeUsage.Input);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, inputModel]);
            var provider = new ModelProvider(inputModel);
            var constructor = provider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public);

            Assert.IsEmpty(constructor.Signature.Parameters);
            Assert.IsTrue(provider.Properties.Single().Body.HasSetter);
            Assert.IsTrue(provider.BaseModelProvider!.Properties.Single().Body.HasSetter);
            Assert.IsTrue(provider.Properties.Single().WireInfo!.IsRequired);
        }

        [Test]
        public void RelaxedOverridePreservesRequiredBaseConstructor()
        {
            var baseProperty = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            var property = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            property.Update(isRequiredInConstructor: false);
            var baseModel = InputFactory.Model("Base", properties: [baseProperty], usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: baseModel, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, inputModel]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var constructor = provider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public);

            Assert.IsEmpty(constructor.Signature.Parameters);
            Assert.AreEqual("value", provider.BaseModelProvider!.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public).Signature.Parameters.Single().Name);
            Assert.IsTrue(provider.Properties.Single().Body.HasSetter);
            Assert.IsTrue(provider.Properties.Single().Modifiers.HasFlag(MethodSignatureModifiers.Override));
            Assert.IsTrue(provider.BaseModelProvider.Properties.Single().Body.HasSetter);
            Assert.That(new TypeProviderWriter(provider).Write().Content, Is.EqualTo(Helpers.GetExpectedFromFile()).NoClip);
        }

        [Test]
        public void RelaxedOverridePreservesFullBaseArguments()
        {
            var baseProperty = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            var property = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            property.Update(isRequiredInConstructor: false);
            var baseModel = InputFactory.Model("Base", properties:
                [
                    baseProperty,
                    InputFactory.Property("mode", InputFactory.Literal.String("fixed"), isRequired: true),
                    InputFactory.Property("enabled", InputFactory.Literal.Bool(true), isRequired: true),
                    InputFactory.Property("version", InputFactory.Literal.Int32(3), isRequired: true),
                    InputFactory.Property("optionalMode", InputFactory.Literal.String("optional")),
                    InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String), isRequired: true)
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: baseModel,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, inputModel]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            Assert.That(new TypeProviderWriter(provider).Write().Content, Is.EqualTo(Helpers.GetExpectedFromFile()).NoClip);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RelaxedOverrideKeepsReadOnlyBaseNonPubliclyWritable(bool relaxRequirement)
        {
            var baseProperty = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true, isReadOnly: true);
            var property = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            if (relaxRequirement)
            {
                property.Update(isRequiredInConstructor: false);
            }
            var baseModel = InputFactory.Model("Base", properties: [baseProperty], usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: baseModel,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var partialProperty = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            partialProperty.Update(isRequiredInConstructor: false);
            var partialModel = InputFactory.Model("Partial", properties: [partialProperty], baseModel: baseModel,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, inputModel, partialModel]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            Assert.IsTrue(provider.Properties.Single().Modifiers.HasFlag(MethodSignatureModifiers.New));
            Assert.IsTrue(provider.Properties.Single().Body.HasSetter);
            Assert.IsTrue(provider.BaseModelProvider!.Properties.Single().WireInfo!.IsReadOnly);
            Assert.That(new TypeProviderWriter(provider.BaseModelProvider).Write().Content, Is.EqualTo(Helpers.GetExpectedFromFile("Base")).NoClip);
            Assert.That(new TypeProviderWriter(provider).Write().Content,
                Is.EqualTo(Helpers.GetExpectedFromFile(relaxRequirement ? "Resource" : "RequiredResource")).NoClip);
        }

        [TestCase(InputModelTypeUsage.Xml, false)]
        [TestCase(InputModelTypeUsage.Xml, true)]
        [TestCase(InputModelTypeUsage.MultipartFormData, false)]
        [TestCase(InputModelTypeUsage.MultipartFormData, true)]
        public void RelaxedOverrideUsesNonValidatingNonJsonBase(InputModelTypeUsage format, bool includeIntermediate)
        {
            var baseProperty = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            var property = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            property.Update(isRequiredInConstructor: false);
            var usage = InputModelTypeUsage.Input | format;
            var baseModel = InputFactory.Model("Base", properties: [baseProperty], usage: usage);
            var middle = includeIntermediate
                ? InputFactory.Model("Middle", baseModel: baseModel, properties: [InputFactory.Property("note", InputPrimitiveType.String)], usage: usage)
                : baseModel;
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: middle, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: includeIntermediate ? [baseModel, middle, inputModel] : [baseModel, inputModel]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var baseProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseModel)!;

            Assert.IsTrue(baseProvider.Constructors.Any(c => c.Signature.Modifiers == (MethodSignatureModifiers.Private | MethodSignatureModifiers.Protected)));
            Assert.That(new TypeProviderWriter(baseProvider).Write().Content, Is.EqualTo(Helpers.GetExpectedFromFile("Base")).NoClip);
            if (includeIntermediate)
            {
                Assert.That(new TypeProviderWriter(provider.BaseModelProvider!).Write().Content, Is.EqualTo(Helpers.GetExpectedFromFile("Middle")).NoClip);
            }
            Assert.That(new TypeProviderWriter(provider).Write().Content,
                Is.EqualTo(Helpers.GetExpectedFromFile(includeIntermediate ? "ResourceWithMiddle" : "Resource")).NoClip);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RequiredOverrideInitializesRelaxedBaseProperty(bool rename)
        {
            var baseProperty = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            baseProperty.Update(isRequiredInConstructor: false);
            var property = InputFactory.Property(rename ? "renamedValue" : "value", InputPrimitiveType.String, isRequired: true);
            property.Update(originalName: "value");
            var baseModel = InputFactory.Model("Base", properties: [baseProperty], usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: baseModel, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, inputModel]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            Assert.That(new TypeProviderWriter(provider).Write().Content,
                Is.EqualTo(Helpers.GetExpectedFromFile(rename ? "Renamed" : null)).NoClip);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void RenamedNarrowedLiteralPreservesInitialization(bool baseRequired, bool includeMiddle)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var baseModel = InputFactory.Model("Base",
                properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: baseRequired)], usage: usage);
            var middle = includeMiddle ? InputFactory.Model("Middle", properties: [], baseModel: baseModel, usage: usage) : baseModel;
            var property = InputFactory.Property("renamedValue", InputFactory.Literal.String("fixed"), isRequired: true);
            property.Update(originalName: "value");
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: middle, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: includeMiddle ? [baseModel, middle, inputModel] : [baseModel, inputModel]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var output = provider.Properties.Single();

            Assert.IsFalse(output.Modifiers.HasFlag(MethodSignatureModifiers.New));
            Assert.IsInstanceOf<AutoPropertyBody>(output.Body);
            Assert.IsEmpty(provider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public).Signature.Parameters);
            Assert.That(new TypeProviderWriter(provider).Write().Content,
                Is.EqualTo(Helpers.GetExpectedFromFile($"{(baseRequired ? "Required" : "Optional")}{(includeMiddle ? "Middle" : null)}")).NoClip);
        }

        [TestCase(false, false, false, "Resource")]
        [TestCase(true, false, false, "Resource")]
        [TestCase(true, true, false, "Resource")]
        [TestCase(true, false, true, "Resource")]
        [TestCase(true, false, false, "ValueProperty")]
        public void DifferentDeclarationsWithSameClientNameRemainDistinct(bool collide, bool reserveSuffix, bool renameBase, string modelName)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var baseProperty = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true, serializedName: "original");
            baseProperty.Update(originalName: "original");
            var baseModel = InputFactory.Model("Base", properties: [baseProperty], usage: usage);
            var middleProperty = InputFactory.Property("baseValue", InputPrimitiveType.String, isRequired: true, serializedName: "original");
            middleProperty.Update(originalName: "original");
            var middle = renameBase ? InputFactory.Model("Middle", properties: [middleProperty], baseModel: baseModel, usage: usage) : baseModel;
            var property = InputFactory.Property(collide ? "value" : "other", InputPrimitiveType.String, isRequired: true, serializedName: "other");
            property.Update(originalName: "other");
            var reservedProperty = InputFactory.Property("valueProperty", InputPrimitiveType.String, isRequired: true);
            var inputModel = InputFactory.Model(modelName, properties: reserveSuffix ? [property, reservedProperty] : [property],
                baseModel: middle, usage: usage);
            var leaf = InputFactory.Model("Leaf", properties: [], baseModel: inputModel, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: renameBase ? [baseModel, middle, inputModel, leaf] : [baseModel, inputModel, leaf]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var output = provider.Properties.Single(p => p.InputProperty == property);
            var expectedName = collide ? reserveSuffix || modelName == "ValueProperty" ? "ValueProperty1" : "ValueProperty" : "Other";
            var constructor = provider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public);

            Assert.AreEqual(expectedName, output.Name);
            Assert.IsNull(output.BaseProperty);
            Assert.AreEqual("other", ((InputModelProperty)output.InputProperty!).OriginalName);
            Assert.AreEqual("other", output.WireInfo!.SerializedName);
            Assert.AreEqual(renameBase ? "BaseValue" : "Value", provider.BaseModelProvider!.Properties.Single().Name);
            var expectedParameters = reserveSuffix ? new[] { "value", "valueProperty1", "valueProperty" }
                : new[] { "value", expectedName.ToVariableName() };
            if (renameBase)
            {
                expectedParameters[0] = "baseValue";
            }
            CollectionAssert.AreEqual(expectedParameters, constructor.Signature.Parameters.Select(p => p.Name));
            CollectionAssert.AreEqual(expectedParameters, CodeModelGenerator.Instance.TypeFactory.CreateModel(leaf)!.Constructors
                .Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public).Signature.Parameters.Select(p => p.Name));
            Assert.That(new TypeProviderWriter(provider).Write().Content,
                Is.EqualTo(Helpers.GetExpectedFromFile(modelName == "ValueProperty" ? "ModelName" : renameBase ? "RenamedBase" : reserveSuffix ? "Reserved" : collide ? "Collision" : "Distinct")).NoClip);
        }

        [TestCase("value", true)]
        [TestCase("anotherValue", false)]
        public void RenamedOverridesRespectGrandparentMemberNames(string name, bool hidesGrandparent)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var baseModel = InputFactory.Model("Base",
                properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)], usage: usage);
            var middleProperty = InputFactory.Property("renamedValue", InputPrimitiveType.String, isRequired: true);
            middleProperty.Update(originalName: "value", isRequiredInConstructor: false);
            var middle = InputFactory.Model("Middle", properties: [middleProperty], baseModel: baseModel, usage: usage);
            var property = InputFactory.Property(name, InputPrimitiveType.String, isRequired: true);
            property.Update(originalName: "value", isRequiredInConstructor: false);
            var leaf = InputFactory.Model("Leaf", properties: [property], baseModel: middle, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, middle, leaf]);
            var output = CodeModelGenerator.Instance.TypeFactory.CreateModel(leaf)!.Properties.Single();

            Assert.AreEqual(hidesGrandparent, output.Modifiers.HasFlag(MethodSignatureModifiers.New));
            Assert.IsFalse(output.Modifiers.HasFlag(MethodSignatureModifiers.Override));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ReadOnlyCollectionOverridesShareCompatibleStorage(bool dictionary, bool rename)
        {
            var type = dictionary ? (InputType)InputFactory.Dictionary(InputPrimitiveType.String) : InputFactory.Array(InputPrimitiveType.String);
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var baseModel = InputFactory.Model("Base",
                properties: [InputFactory.Property("items", type, isRequired: true, isReadOnly: true)], usage: usage);
            var property = InputFactory.Property(rename ? "renamedItems" : "items", type, isRequired: true);
            property.Update(originalName: "items", isRequiredInConstructor: false);
            var model = InputFactory.Model("Resource", properties: [property], baseModel: baseModel, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, model]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(model)!;
            var output = provider.Properties.Single();
            var baseOutput = provider.BaseModelProvider!.Properties.Single();

            Assert.AreNotEqual(baseOutput.Type, output.Type);
            Assert.IsNotNull(baseOutput.BackingField);
            Assert.AreSame(baseOutput.BackingField, output.BackingField);
            Assert.IsFalse(baseOutput.Body.HasSetter);
            Assert.AreEqual(!rename, output.Modifiers.HasFlag(MethodSignatureModifiers.New));
        }

        [TestCase(InputModelTypeUsage.Json)]
        [TestCase(InputModelTypeUsage.Xml)]
        public void InheritedRelaxedOverrideReplacesAncestorConstructorRequirement(InputModelTypeUsage format)
        {
            var usage = InputModelTypeUsage.Input | format;
            var baseModel = InputFactory.Model("Base", properties:
                [
                    InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("title", InputPrimitiveType.String, isRequired: true)
                ], usage: usage);
            var property = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            property.Update(isRequiredInConstructor: false);
            var middle = InputFactory.Model("Middle", properties: [property], baseModel: baseModel, usage: usage);
            var leaf = InputFactory.Model("Leaf", properties: [], baseModel: middle, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, middle, leaf]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(leaf)!;
            var constructor = provider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public);

            CollectionAssert.AreEqual(new[] { "title" }, constructor.Signature.Parameters.Select(p => p.Name));
            CollectionAssert.AreEqual(new[] { "title" }, constructor.Signature.Initializer!.Arguments.Select(a => a.ToDisplayString()));
            CollectionAssert.AreEqual(new[] { "value", "title" },
                provider.BaseModelProvider!.BaseModelProvider!.Constructors
                    .Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public).Signature.Parameters.Select(p => p.Name));
        }

        [Test]
        public void ForwardedReadOnlyIntermediatePreservesSetterAccessibility()
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var baseModel = InputFactory.Model("Base",
                properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)], usage: usage);
            var middle = InputFactory.Model("Middle", baseModel: baseModel,
                properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true, isReadOnly: true)], usage: usage);
            var property = InputFactory.Property("value", InputPrimitiveType.String, isRequired: true);
            property.Update(isRequiredInConstructor: false);
            var leaf = InputFactory.Model("Leaf", properties: [property], baseModel: middle, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, middle, leaf]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(middle)!;
            var outputProperty = provider.Properties.Single();
            var setterModifiers = outputProperty.Body switch
            {
                AutoPropertyBody body => body.SetterModifiers,
                MethodPropertyBody body => body.SetterModifiers,
                _ => MethodSignatureModifiers.None
            };

            Assert.AreEqual(MethodSignatureModifiers.Private | MethodSignatureModifiers.Protected, setterModifiers);
            Assert.IsTrue(outputProperty.WireInfo!.IsReadOnly);
            Assert.IsTrue(CodeModelGenerator.Instance.TypeFactory.CreateModel(leaf)!.Properties.Single().Body.HasSetter);
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void RenamedOverridesMatchDeclarationIdentity(bool requiredInConstructor, bool isOverride)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var baseModel = InputFactory.Model("Base", properties:
                [
                    InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("title", InputPrimitiveType.String, isRequired: true)
                ], usage: usage);
            var property = InputFactory.Property("renamedValue", InputPrimitiveType.String, isRequired: true, wireName: "value");
            property.Update(isRequiredInConstructor: requiredInConstructor, originalName: isOverride ? "value" : "other");
            var inputModel = InputFactory.Model("Resource", properties: [property], baseModel: baseModel, usage: usage);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, inputModel]);
            var provider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var constructor = provider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public);

            CollectionAssert.AreEqual(isOverride
                ? requiredInConstructor ? new[] { "title", "renamedValue" } : new[] { "title" }
                : new[] { "value", "title" }, constructor.Signature.Parameters.Select(p => p.Name));
            Assert.AreEqual(isOverride, provider.Properties.Single().BaseProperty is not null);
            Assert.That(new TypeProviderWriter(provider).Write().Content,
                Is.EqualTo(Helpers.GetExpectedFromFile(isOverride ? requiredInConstructor ? "Required" : "Relaxed" : "Unrelated")).NoClip);
        }

        [Test]
        public async Task ConstructorRequirementsPreservePublishedOverload()
        {
            var title = InputFactory.Property("title", InputPrimitiveType.String, isRequired: true);
            var state = InputFactory.Property("state", InputPrimitiveType.String, isRequired: true);
            state.Update(isRequiredInConstructor: false);
            var inputModel = InputFactory.Model("Resource", properties: [title, state], usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var provider = (ModelProvider)CodeModelGenerator.Instance.OutputLibrary.TypeProviders.Single(t => t.Name == "Resource");

            provider.ProcessTypeForBackCompatibility();

            var constructors = provider.Constructors.Where(c => c.Signature.Modifiers == MethodSignatureModifiers.Public).ToArray();
            Assert.AreEqual(2, constructors.Length);
            Assert.AreEqual(1, constructors[0].Signature.Parameters.Count);
            Assert.AreEqual(2, constructors[1].Signature.Parameters.Count);
            Assert.AreEqual("title", constructors[1].Signature.Initializer!.Arguments.Single().ToDisplayString());
            Assert.AreEqual(Helpers.GetExpectedFromFile(), new TypeProviderWriter(provider).Write().Content);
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
                InputFactory.Property("optionalUnknown", InputPrimitiveType.Any)
             };

            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (InputType inputType) =>
            {
                // Lookup the inputType in the list and return the corresponding CSharpType
                var inputModelProperty = properties.Where(prop => prop.Type.Name == inputType.Name).FirstOrDefault();
                if (inputModelProperty != null)
                {
                    return GetCSharpType(inputModelProperty.Type);
                }
                else
                {
                    throw new ArgumentException("Unsupported input type.");
                }
            });

            var inputModel = InputFactory.Model("TestModel", properties: properties);

            var modelTypeProvider = new ModelProvider(inputModel);
            var ctors = modelTypeProvider.Constructors;
            Assert.IsNotNull(ctors);

            Assert.AreEqual(2, ctors.Count);

            var initializationCtor = ctors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(initializationCtor);
            Assert.AreEqual(MethodSignatureModifiers.Public, initializationCtor!.Signature.Modifiers);
            Assert.AreEqual(3, initializationCtor.Signature.Parameters.Count);

            var secondaryCtor = ctors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(secondaryCtor);
            Assert.AreEqual(6, secondaryCtor!.Signature.Parameters.Count);
        }

        [Test]
        public void TestBuildConstructor_ValidateConstructorsInDerivedModel()
        {
            var additionalProperties = InputPrimitiveType.String;
            var baseProperties = new List<InputModelProperty>
            {
                InputFactory.Property("prop1", InputPrimitiveType.String, isRequired: true),
                InputFactory.Property("prop2", InputPrimitiveType.String)
            };
            var derivedProperties = new List<InputModelProperty>
            {
                InputFactory.Property("prop3", InputPrimitiveType.String, isRequired: true),
                InputFactory.Property("prop4", InputPrimitiveType.String)
            };
            var inputDerived = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Input, properties: derivedProperties);
            var inputBase = InputFactory.Model(
                "baseModel",
                usage: InputModelTypeUsage.Input,
                properties: baseProperties,
                derivedModels: [inputDerived],
                additionalProperties: additionalProperties);

            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputBase);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputDerived);

            Assert.NotNull(baseModel);
            var baseCtors = baseModel!.Constructors;
            Assert.AreEqual(2, baseCtors.Count);
            Assert.NotNull(derivedModel);
            var derivedCtors = derivedModel!.Constructors;
            Assert.AreEqual(2, derivedCtors.Count);

            var baseCtor = baseCtors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            var derivedCtor = derivedCtors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.NotNull(baseCtor);
            Assert.NotNull(derivedCtor);

            var baseParameters = baseCtor!.Signature.Parameters;
            var derivedParameters = derivedCtor!.Signature.Parameters;
            Assert.AreEqual(1, baseParameters.Count);
            Assert.AreEqual("prop1", baseParameters[0].Name);
            Assert.AreEqual(new CSharpType(typeof(string)), baseParameters[0].Type);
            Assert.AreEqual(2, derivedParameters.Count);
            Assert.AreEqual("prop1", derivedParameters[0].Name);
            Assert.AreEqual(new CSharpType(typeof(string)), derivedParameters[0].Type);
            Assert.AreEqual("prop3", derivedParameters[1].Name);
            Assert.AreEqual(new CSharpType(typeof(string)), derivedParameters[1].Type);

            // validate the secondary constructor
            var secondaryCtor = baseCtors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            var derivedSecondaryCtor = derivedCtors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.NotNull(secondaryCtor);
            Assert.NotNull(derivedSecondaryCtor);

            var secondaryCtorParameters = secondaryCtor!.Signature.Parameters;
            var derivedSecondaryCtorParams = derivedSecondaryCtor!.Signature.Parameters;

            // validate secondary constructor
            Assert.AreEqual(4, secondaryCtorParameters.Count); // 2 properties + 1 additionalRawData + additional props
            Assert.AreEqual("prop1", secondaryCtorParameters[0].Name);
            Assert.AreEqual(new CSharpType(typeof(string)), secondaryCtorParameters[0].Type);
            Assert.AreEqual("prop2", secondaryCtorParameters[1].Name);
            Assert.AreEqual(new CSharpType(typeof(string), true), secondaryCtorParameters[1].Type);
            Assert.AreEqual("additionalProperties", secondaryCtorParameters[2].Name);
            Assert.AreEqual(new CSharpType(typeof(IDictionary<string, string>)), secondaryCtorParameters[2].Type);
            Assert.AreEqual("additionalBinaryDataProperties", secondaryCtorParameters[3].Name);
            Assert.AreEqual(new CSharpType(typeof(IDictionary<string, BinaryData>)), secondaryCtorParameters[3].Type);
            // validate derived secondary constructor
            Assert.AreEqual(6, derivedSecondaryCtorParams.Count); // all base props + 2 properties + 1 additionalRawData + additional props
            Assert.AreEqual("prop1", derivedSecondaryCtorParams[0].Name);
            Assert.AreEqual(new CSharpType(typeof(string)), derivedSecondaryCtorParams[0].Type);
            Assert.AreEqual("prop2", derivedSecondaryCtorParams[1].Name);
            Assert.AreEqual(new CSharpType(typeof(string), true), derivedSecondaryCtorParams[1].Type);
            Assert.AreEqual("additionalProperties", derivedSecondaryCtorParams[2].Name);
            Assert.AreEqual(new CSharpType(typeof(IDictionary<string, string>)), derivedSecondaryCtorParams[2].Type);
            Assert.AreEqual("additionalBinaryDataProperties", derivedSecondaryCtorParams[3].Name);
            Assert.AreEqual(new CSharpType(typeof(IDictionary<string, BinaryData>)), derivedSecondaryCtorParams[3].Type);
            Assert.AreEqual("prop3", derivedSecondaryCtorParams[4].Name);
            Assert.AreEqual(new CSharpType(typeof(string)), derivedSecondaryCtorParams[4].Type);
            Assert.AreEqual("prop4", derivedSecondaryCtorParams[5].Name);
            Assert.AreEqual(new CSharpType(typeof(string), isNullable: true), derivedSecondaryCtorParams[5].Type);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestBuildSecondaryConstructor(bool containsAdditionalProperties)
        {
            InputType? additionalProperties = containsAdditionalProperties ? InputPrimitiveType.Int64 : null;
            var inputModel = InputFactory.Model("TestModel", properties: [], additionalProperties: additionalProperties);
            var modelTypeProvider = new ModelProvider(inputModel);
            var secondaryConstructor = modelTypeProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));

            Assert.IsNotNull(secondaryConstructor);
            var constructorSignature = secondaryConstructor?.Signature;
            Assert.IsNotNull(constructorSignature);

            if (containsAdditionalProperties)
            {
                Assert.AreEqual(2, constructorSignature?.Parameters.Count);
                var additionalPropertiesParam = constructorSignature?.Parameters[0];
                Assert.IsNotNull(additionalPropertiesParam);
                Assert.AreEqual("additionalProperties", additionalPropertiesParam?.Name);
                Assert.AreEqual(new CSharpType(typeof(IDictionary<string, long>)), additionalPropertiesParam?.Type);
                var rawDataParam = constructorSignature?.Parameters[1];
                Assert.IsNotNull(rawDataParam);
                Assert.AreEqual("additionalBinaryDataProperties", rawDataParam?.Name);
            }
            else
            {
                Assert.AreEqual(1, constructorSignature?.Parameters.Count);
                var param = constructorSignature?.Parameters[0];
                Assert.IsNotNull(param);
                Assert.AreEqual("additionalBinaryDataProperties", param?.Name);
            }
        }

        [Test]
        public async Task BackCompat_BaseTypeChangePreservesGeneratedRootBase()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [derivedModel, currentBase, previousBase],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            using var emitterStream = new MemoryStream();
            using var emitter = new Emitter(emitterStream);
            mockGenerator.Setup(generator => generator.Emitter).Returns(emitter);

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("PreviousBase", provider.BaseType?.Name);
            Assert.AreEqual("PreviousBase", provider.BaseModelProvider?.Name);

            emitter.WriteBufferedMessages();
            emitterStream.Position = 0;
            using var reader = new StreamReader(emitterStream, Encoding.UTF8, leaveOpen: true);
            using var output = JsonDocument.Parse(await reader.ReadToEndAsync());
            var trace = output.RootElement.GetProperty("params");
            var message = trace.GetProperty("message").GetString();
            Assert.Multiple(() =>
            {
                Assert.That(trace.GetProperty("level").GetString(), Is.EqualTo("info"));
                Assert.That(message, Does.Contain("Model Base Type Preserved"));
                Assert.That(message, Does.Contain("Changed base type of model 'DerivedModel' from 'Sample.Models.CurrentBase' to 'Sample.Models.PreviousBase'"));
            });
        }

        [Test]
        public async Task BackCompat_BaseTypeChangePreservesMappedRootBase()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("child", InputPrimitiveType.String)],
                baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.Multiple(() =>
            {
                Assert.AreEqual(nameof(Exception), provider.BaseType?.Name);
                Assert.IsInstanceOf<SystemObjectModelProvider>(provider.BaseModelProvider);
                Assert.That(provider.Properties.Select(property => property.Name), Does.Contain("Child"),
                    "The derived model's own property must remain generated after mapped-base restoration");
                Assert.That(provider.FullConstructor.Signature.Parameters.Select(parameter => parameter.Name),
                    Does.Contain("child"),
                    "The derived model's own property must remain in constructor generation");
                Assert.IsNotNull(provider.FullConstructor.Signature.Initializer,
                    "The derived constructor must continue chaining to the mapped base");
            });

            var modelOutput = new TypeProviderWriter(provider).Write().Content;
            Assert.Multiple(() =>
            {
                Assert.That(modelOutput, Does.Contain("class DerivedModel : global::System.Exception"));
                Assert.That(modelOutput, Does.Contain("Child"));
            });
        }

        [Test]
        public async Task BackCompat_MappedRootBaseDiscoveryIsIndependentOfInputOrder()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [derivedModel, currentBase, previousBase],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo(nameof(Exception)));
        }

        [Test]
        public async Task BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            CSharpType? requestedBase = null;

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                createLastContractModelBase: (previousBase, currentModel) =>
                {
                    requestedBase = previousBase;
                    return new CSharpType(typeof(Exception));
                });

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.Multiple(() =>
            {
                Assert.That(requestedBase?.AreNamesEqual(new CSharpType(typeof(Exception))), Is.True);
                Assert.That(provider.BaseType?.AreNamesEqual(new CSharpType(typeof(Exception))), Is.True);
                Assert.That(provider.BaseModelProvider, Is.InstanceOf<SystemObjectModelProvider>());
                Assert.That(((SystemObjectModelProvider)provider.BaseModelProvider!).SystemType.FrameworkType, Is.EqualTo(typeof(Exception)));
                Assert.That(provider.BaseModelProvider.Properties.Select(property => property.Name), Does.Contain("Message"));
                Assert.That(provider.BaseModelProvider.FullConstructor.Signature.Parameters, Is.Not.Empty);
                Assert.That(provider.BaseModelProvider.FullConstructor.Signature.Parameters,
                    Is.All.Matches<ParameterProvider>(parameter => parameter.Property is not null));
                Assert.That(CodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.ContainsKey(provider.BaseType!), Is.False,
                    "A restored provider must remain local to its derived model rather than affecting unrelated models");
            });
        }

        // https://github.com/microsoft/typespec/issues/12301
        [TestCase(true)]
        [TestCase(false)]
        public async Task BackCompat_DownstreamMappedBaseRestoresWithOrWithoutCurrentInputBase(bool hasCurrentInputBase)
        {
            var message = InputFactory.Property("message", InputPrimitiveType.String, isRequired: true);
            var child = InputFactory.Property("child", InputPrimitiveType.String);
            var currentBase = InputFactory.Model("CurrentBase", properties: [message]);
            // The flat case has no input base at all, rather than an empty current base.
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: hasCurrentInputBase ? [child] : [message, child],
                baseModel: hasCurrentInputBase ? currentBase : null);
            var mappedType = new CSharpType(typeof(Exception));
            CSharpType? requestedBase = null;

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: hasCurrentInputBase ? [currentBase, derivedModel] : [derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) =>
                {
                    requestedBase = previousBase;
                    return mappedType;
                },
                isLastContractModelBasePropertyCompatible: (mappedBase, currentProperty, lastContractProperty) =>
                    currentProperty.Name == "message" && lastContractProperty.Name == "Message");

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");
            var initializationConstructor = provider.Constructors[0];

            Assert.Multiple(() =>
            {
                Assert.That(requestedBase?.AreNamesEqual(mappedType), Is.True,
                    "A flat input model must still be considered for downstream last-contract base mapping");
                Assert.That(provider.BaseType?.AreNamesEqual(mappedType), Is.True,
                    "Compatible properties must permit restoring the shipped framework base even without a current input base");
                Assert.That(provider.BaseModelProvider, Is.InstanceOf<SystemObjectModelProvider>());
                Assert.That(provider.Properties.Select(property => property.Name), Is.EqualTo(new[] { "Child" }),
                    "The mapped property must be inherited, while the model's own property must remain declared");
                Assert.That(initializationConstructor.Signature.Parameters.Select(parameter => parameter.Name),
                    Is.EqualTo(new[] { "message" }));
                Assert.That(initializationConstructor.Signature.Initializer?.IsBase, Is.True);
                Assert.That(initializationConstructor.Signature.Initializer?.Arguments.Count, Is.EqualTo(1));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BackCompat_FlatMappedBasePreservesOwnPropertiesAndInputOwnership(bool hasAdditionalProperties)
        {
            var message = InputFactory.Property("message", InputPrimitiveType.String, isReadOnly: true);
            var child = InputFactory.Property("child", InputPrimitiveType.Int32, isRequired: true);
            var model = InputFactory.Model(
                "DerivedModel",
                properties: [message, child],
                additionalProperties: hasAdditionalProperties ? InputPrimitiveType.Int32 : null);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [model],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(provider => provider.Name == "DerivedModel");

            Assert.Multiple(() =>
            {
                Assert.That(provider.BaseType?.Name, Is.EqualTo(nameof(Exception)));
                Assert.That(provider.Properties.Select(property => property.Name), Does.Contain("Child").And.Not.Contain("Message"));
                Assert.That(provider.Constructors[0].Signature.Parameters.Select(parameter => parameter.Name),
                    Is.EqualTo(new[] { "child" }));
                Assert.That(provider.FullConstructor.Signature.Parameters.Select(parameter => parameter.Name),
                    Does.Contain("message").And.Contain("child"));
                Assert.That(model.BaseModel, Is.Null);
                Assert.That(model.Properties, Is.EqualTo(new[] { message, child }));
                Assert.That(message.EnclosingType, Is.SameAs(model));
                Assert.That(child.EnclosingType, Is.SameAs(model));
                Assert.That(model.AdditionalProperties, Is.SameAs(hasAdditionalProperties ? InputPrimitiveType.Int32 : null));
            });
        }

        [TestCase("type", false)]
        [TestCase("accessor", false)]
        [TestCase("type", true)]
        public async Task BackCompat_FlatMappedBaseRejectsIncompatibleProperty(string mismatch, bool useWireAlias)
        {
            var model = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property(useWireAlias ? "renamed" : "message",
                    mismatch == "type" ? InputPrimitiveType.Int32 : InputPrimitiveType.String,
                    isReadOnly: mismatch != "accessor", serializedName: "message")]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [model],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(provider => provider.Name == "DerivedModel");

            Assert.Multiple(() =>
            {
                Assert.That(provider.BaseType, Is.Null);
                Assert.That(provider.Properties.Select(property => property.Name), Does.Contain(useWireAlias ? "Renamed" : "Message"));
            });
        }

        [TestCase("type", false)]
        [TestCase("properties.type", true)]
        public void BackCompat_FlatMappedPropertyIdentityPreservesFullWirePath(string wireName, bool overlaps)
        {
            var current = InputFactory.Property("renamed", InputPrimitiveType.String, serializedName: wireName);
            var enclosingType = new ModelProvider(InputFactory.Model("HistoricalBase"));
            var historical = new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), "ResourceType",
                new AutoPropertyBody(false), enclosingType,
                attributes: [new AttributeStatement(
                    new CSharpType("WirePathAttribute", "Sample", false, false, null, [], false, false),
                    Snippet.Literal((object)"properties.type"))]);

            Assert.That(MappedModelBaseCompatibility.HasKnownPropertyIdentity(current, historical), Is.EqualTo(overlaps));
        }

        [TestCase(false, null, "newValue", false)]
        [TestCase(false, "oldValue", "oldValue", false)]
        [TestCase(false, "oldValue", "newValue", true)]
        [TestCase(false, "properties.value", "value", true)]
        [TestCase(false, "properties.value", "properties.value", false)]
        [TestCase(false, "oldValue", "OldValue", true)]
        [TestCase(true, null, "newValue", false)]
        [TestCase(true, "oldValue", "oldValue", false)]
        [TestCase(true, "oldValue", "newValue", true)]
        [TestCase(true, "properties.value", "value", true)]
        [TestCase(true, "properties.value", "properties.value", false)]
        [TestCase(true, "oldValue", "OldValue", true)]
        public void BackCompat_FlatMappedKnownWireMetadataUsesFullOrdinalIdentity(
            bool useWirePath, string? historicalWireName, string currentWireName, bool conflicts)
        {
            var current = InputFactory.Property("value", InputPrimitiveType.String, serializedName: currentWireName);
            var historical = new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), "Value",
                new AutoPropertyBody(false), new ModelProvider(InputFactory.Model("HistoricalBase")),
                attributes: useWirePath && historicalWireName is not null
                    ? [new AttributeStatement(
                        new CSharpType("WirePathAttribute", "Sample", false, false, null, [], false, false),
                        Snippet.Literal((object)historicalWireName))]
                    : []);
            if (!useWirePath && historicalWireName is not null)
            {
                historical.WireInfo = new PropertyWireInformation(
                    SerializationFormat.Default, false, false, false, false, historicalWireName, false, false);
            }

            Assert.That(MappedModelBaseCompatibility.HasConflictingKnownWireMetadata(current, historical), Is.EqualTo(conflicts));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BackCompat_FlatMappedBaseRequiresDownstreamOptInForExistingProvider(bool allowMapping)
        {
            var existing = InputFactory.Model("ExistingBase",
                properties: [InputFactory.Property("message", InputPrimitiveType.String, isReadOnly: true)]);
            var message = InputFactory.Property("message", InputPrimitiveType.String, isReadOnly: true);
            var model = InputFactory.Model("DerivedModel", properties: [message]);
            var askedForMapping = false;
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [existing, model],
                createModelCore: input => input == existing
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) =>
                {
                    askedForMapping = true;
                    return allowMapping ? mappedType : null;
                });

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(provider => provider.Name == "DerivedModel");
            var existingProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(existing)!;

            Assert.Multiple(() =>
            {
                Assert.That(askedForMapping, Is.True);
                Assert.That(provider.BaseType?.Name, Is.EqualTo(allowMapping ? nameof(Exception) : null));
                Assert.That(existingProvider.InputModel, Is.SameAs(existing));
                Assert.That(existing.Properties.Single().EnclosingType, Is.SameAs(existing));
                Assert.That(message.EnclosingType, Is.SameAs(model));
                if (allowMapping)
                {
                    Assert.That(provider.BaseModelProvider, Is.Not.SameAs(existingProvider));
                    Assert.That(provider.BaseModelProvider!.InputModel, Is.SameAs(model));
                }
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BackCompat_FlatMappedBaseRejectsAmbiguousPropertyMapping(bool manyToOne)
        {
            var properties = manyToOne
                ? new[] { InputFactory.Property("first", InputPrimitiveType.String), InputFactory.Property("second", InputPrimitiveType.String) }
                : new[] { InputFactory.Property("message", InputPrimitiveType.String) };
            var model = InputFactory.Model("DerivedModel", properties: properties);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [model],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)),
                isLastContractModelBasePropertyCompatible: (mappedBase, currentProperty, previousProperty) =>
                    previousProperty.Name == "Message" || !manyToOne && previousProperty.Name == "HelpLink");

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(provider => provider.Name == "DerivedModel");
            Assert.That(provider.BaseType, Is.Null);
        }

        [Test]
        public async Task BackCompat_MappedCandidateWithInputHierarchyIsUnsupported()
        {
            var mappedBase = InputFactory.Model("MappedBase", properties: []);
            var mappedInput = InputFactory.Model("MappedInput", properties: [], baseModel: mappedBase);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var model = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [mappedBase, mappedInput, currentBase, model]);

            var compatibility = new ModelBaseTypeCompatibility(new ModelProvider(model));
            Assert.That(compatibility.IsSupportedModelBase(
                new SystemObjectModelProvider(new CSharpType(typeof(Exception)), mappedInput)), Is.False);
        }

        [Test]
        public void BackCompat_MappedFrameworkBaseRejectsMissingParameterlessConstructor()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var mappedBase = new SystemObjectModelProvider(
                new CSharpType(typeof(System.Globalization.CultureInfo)),
                currentBase);

            Assert.That(mappedBase.HasReconstructibleLastContractConstructor, Is.False);
        }

        [Test]
        public void BackCompat_DownstreamMappedBaseSupportsImplicitParameterlessConstructor()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var mappedBase = new SystemObjectModelProvider(
                new CSharpType(typeof(Exception)),
                currentBase,
                new NonModelTypeProvider());

            Assert.Multiple(() =>
            {
                Assert.That(mappedBase.HasReconstructibleLastContractConstructor, Is.True);
                Assert.That(mappedBase.FullConstructor.Signature.Parameters, Is.Empty);
            });
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsNonPropertyConstructor()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                createLastContractModelBase: (previousBase, currentModel) => previousBase);

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A mapped base must be rejected when none of its shipped constructors can be reconstructed from its properties");
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsUncallableInitializationConstructor()
        {
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(System.Globalization.CultureInfo)),
                isLastContractModelBasePropertyCompatible: (mappedBase, currentProperty, lastContractProperty) =>
                    currentProperty.Name == "name" && lastContractProperty.Name == "Name");

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "Restoration must be rejected when the generated initialization constructor cannot call the mapped base");
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsRequiredPropertyMissingFromConstructor()
        {
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("source", InputPrimitiveType.String, isRequired: true)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A required mapped property must be supplied by the reconstructed shipped constructor");
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsOptionalPropertyMissingFromConstructor()
        {
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("source", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A mapped property must not be dropped when the reconstructed shipped constructor omits it");
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBasePreservesRequiredInitializationParameters()
        {
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("message", InputPrimitiveType.String, isRequired: true)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)),
                isLastContractModelBasePropertyCompatible: (mappedBase, currentProperty, lastContractProperty) =>
                    currentProperty.Name == "message" && lastContractProperty.Name == "Message");

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");
            var initializationConstructor = provider.Constructors[0];
            var currentBaseProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(currentBase)!;

            Assert.Multiple(() =>
            {
                Assert.That(provider.BaseType?.Name, Is.EqualTo(nameof(Exception)));
                Assert.That(initializationConstructor.Signature.Parameters.Select(parameter => parameter.Name),
                    Is.EqualTo(new[] { "message" }));
                Assert.That(initializationConstructor.Signature.Initializer?.Arguments.Count, Is.EqualTo(1));
                Assert.That(currentBaseProvider.Properties.Single().Body.HasSetter, Is.True,
                    "Mapped reconciliation must not mutate the cached property owned by the displaced current base");
            });
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRestoresOptionalFlatProperties()
        {
            var model = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("message", InputPrimitiveType.String)]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [model],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)),
                isLastContractModelBasePropertyCompatible: (mappedBase, currentProperty, lastContractProperty) =>
                    currentProperty.Name == "message" && lastContractProperty.Name == "Message");

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.Multiple(() =>
            {
                Assert.That(provider.BaseType?.Name, Is.EqualTo(nameof(Exception)));
                Assert.That(provider.Properties, Is.Empty);
                Assert.That(provider.FullConstructor.Signature.Initializer?.IsBase, Is.True);
            });
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsManyToOnePropertyMapping()
        {
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties:
                [
                    InputFactory.Property("first", InputPrimitiveType.String),
                    InputFactory.Property("second", InputPrimitiveType.String)
                ]);
            var model = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, model],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)),
                isLastContractModelBasePropertyCompatible: (mappedBase, currentProperty, lastContractProperty) =>
                    lastContractProperty.Name == "Message");

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.Multiple(() =>
            {
                Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                    "A mapped base must be rejected when multiple current properties map to one shipped property");
            });
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsEffectivePropertyCollision()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("message", InputPrimitiveType.String)],
                baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A current property must not be hidden by a property that exists only on the effective mapped base");
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsMissingCurrentBaseProperty()
        {
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("currentOnly", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A property inherited from the current base must not disappear when that base is replaced");
        }

        [Test]
        public async Task BackCompat_MappedBaseRestorationAllowsUnrelatedCustomCode()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Current"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("LastContract"),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.Multiple(() =>
            {
                Assert.That(provider.CustomCodeView, Is.Not.Null);
                Assert.That(provider.CustomCodeView!.BaseType, Is.Null);
                Assert.That(provider.CustomCodeView.Properties.Select(property => property.Name), Does.Contain("CustomValue"));
                Assert.That(provider.BaseType?.AreNamesEqual(new CSharpType(typeof(Exception))), Is.True);
            });
        }

        [Test]
        public async Task BackCompat_MappedBaseRestorationRejectsCustomMemberCollision()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A custom member must not unexpectedly hide a property introduced by the restored base");
        }

        [Test]
        public async Task BackCompat_MappedBaseRestorationRejectsCustomMethodCollision()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A custom method must not unexpectedly hide a property introduced by the restored base");
        }

        [Test]
        public async Task BackCompat_MappedBaseRestorationRejectsInheritedFrameworkMemberCollision()
        {
            var mappedInput = InputFactory.Model("MappedInput", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == mappedInput
                    ? new SystemObjectModelProvider(new CSharpType(typeof(Exception)), input)
                    : new ModelProvider(input),
                inputModelTypes: [derivedModel, currentBase, mappedInput],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A custom member must not hide a method inherited from the restored framework base");
        }

        [Test]
        public async Task BackCompat_MappedBaseRestorationRejectsInheritedLastContractMemberCollision()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A custom member must not hide a method inherited from the restored last-contract base");
        }

        [Test]
        public async Task BackCompat_MappedBaseRestorationRejectsCustomConstructor()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Exception)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A custom constructor may contain a base initializer that is incompatible with the restored base");
        }

        [Test]
        public async Task BackCompat_GeneratedBaseRestorationStillRejectsUnrelatedCustomCode()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Current"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("LastContract"));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"));
        }

        [Test]
        public void BackCompat_InputTypeStructuralComparerDistinguishesFilePrimitive()
        {
            Assert.That(
                InputTypeStructuralComparer.Equals(
                    InputFactory.FileType(),
                    new InputPrimitiveType(InputPrimitiveTypeKind.Bytes, "bytes", "TypeSpec.bytes")),
                Is.False);
        }

        [TestCase("dateTime")]
        [TestCase("duration")]
        [TestCase("literal")]
        [TestCase("streaming")]
        public async Task BackCompat_BaseTypeRestorationSupportsMappedLeafPropertyShape(string inputTypeKind)
        {
            InputType CreatePropertyType() => inputTypeKind switch
            {
                "dateTime" => new InputDateTimeType(
                    DateTimeKnownEncoding.Rfc3339,
                    "utcDateTime",
                    "TypeSpec.utcDateTime",
                    InputPrimitiveType.String),
                "duration" => new InputDurationType(
                    DurationKnownEncoding.Iso8601,
                    "duration",
                    "TypeSpec.duration",
                    InputPrimitiveType.String,
                    null),
                "literal" => InputFactory.Literal.String("fixed"),
                "streaming" => new InputStreamingType(
                    "jsonLines",
                    "Sample.jsonLines",
                    InputPrimitiveType.String,
                    ["application/jsonl"]),
                _ => throw new InvalidOperationException($"Unsupported input type kind '{inputTypeKind}'.")
            };
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("value", CreatePropertyType())]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("value", CreatePropertyType())]);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("value", CreatePropertyType())],
                baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createCSharpTypeCore: _ => new CSharpType(typeof(string)),
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual(nameof(Exception), provider.BaseType?.Name);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsAbstractMappedBase()
        {
            var mappedInput = InputFactory.Model("MappedInput", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: []);
            var mappedType = new CSharpType(typeof(Stream));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == mappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [mappedInput, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.IsNull(provider.BaseType,
                "A concrete generated model cannot inherit an abstract mapped base without implementing its abstract members");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsAbstractDownstreamMappedBase()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                createLastContractModelBase: (previousBase, currentModel) => new CSharpType(typeof(Stream)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"),
                "A downstream mapping must pass the same eligibility checks as discovered mapped providers");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationSkipsGeneratedCandidateBeforeBuildingCyclicProperties()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("value", InputPrimitiveType.String)],
                baseModel: currentBase);
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("derived", derivedModel)]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("CurrentBase"));
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationHandlesGeneratedCandidatePropertyCycle()
        {
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("derived", derivedModel)]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo("PreviousBase"));
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationKeepsMappedCurrentBaseAuthoritative()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == currentBase
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual(nameof(Exception), provider.BaseType?.Name,
                "A mapped current base remains authoritative even when its input contract is empty");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationSkipsConstructedGenericBase()
        {
            var mappedInput = InputFactory.Model("GenericPreviousBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: []);
            var mappedType = new CSharpType(
                "GenericPreviousBase",
                "Sample.Models",
                false,
                false,
                null,
                [new CSharpType(typeof(string))],
                true,
                false);

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == mappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [mappedInput, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.IsNull(provider.BaseType);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsAmbiguousMappedBase()
        {
            var firstMappedInput = InputFactory.Model(
                "FirstMappedInput",
                properties:
                [
                    InputFactory.Property("id", InputPrimitiveType.String),
                    InputFactory.Property("other", InputPrimitiveType.String)
                ]);
            var secondMappedInput = InputFactory.Model(
                "SecondMappedInput",
                properties:
                [
                    InputFactory.Property("other", InputPrimitiveType.String),
                    InputFactory.Property("id", InputPrimitiveType.String)
                ]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == firstMappedInput || input == secondMappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [firstMappedInput, secondMappedInput, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var providers = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().ToArray();
            var provider = providers.Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "Restoration must be skipped when multiple mapped providers expose the same compatible CLR base");
        }

        [Test]
        public void BackCompat_MappedContractsWithDifferentSerializationMetadataAreNotEquivalent()
        {
            var firstInput = InputFactory.Model(
                "FirstInput",
                properties:
                [
                    InputFactory.Property(
                        "id",
                        InputPrimitiveType.String,
                        serializationOptions: InputFactory.Serialization.Options(
                            xml: InputFactory.Serialization.Xml("firstId")))
                ]);
            var secondInput = InputFactory.Model(
                "SecondInput",
                properties:
                [
                    InputFactory.Property(
                        "id",
                        InputPrimitiveType.String,
                        serializationOptions: InputFactory.Serialization.Options(
                            xml: InputFactory.Serialization.Xml("secondId")))
                ]);
            var mappedType = new CSharpType(typeof(Exception));

            Assert.That(ModelBaseTypeCompatibility.AreMappedContractsEquivalent(
                new SystemObjectModelProvider(mappedType, firstInput),
                new SystemObjectModelProvider(mappedType, secondInput)), Is.False);
        }

        [TestCase("Ready", "ready", true)]
        [TestCase("Ready", "changed", false)]
        [TestCase("Other", "ready", false)]
        public void BackCompat_MappedContractsRequireEquivalentEnumMembers(string memberName, string wireValue, bool equivalent)
        {
            var firstEnum = InputFactory.StringEnum("Status", [("Ready", "ready")]);
            var secondEnum = InputFactory.StringEnum("Status", [(memberName, wireValue)]);
            var firstInput = InputFactory.Model("FirstInput", properties: [InputFactory.Property("status", firstEnum)]);
            var secondInput = InputFactory.Model("SecondInput", properties: [InputFactory.Property("status", secondEnum)]);
            var mappedType = new CSharpType(typeof(Exception));

            Assert.That(ModelBaseTypeCompatibility.AreMappedContractsEquivalent(
                new SystemObjectModelProvider(mappedType, firstInput),
                new SystemObjectModelProvider(mappedType, secondInput)), Is.EqualTo(equivalent));
        }

        [Test]
        public void BackCompat_MappedContractsWithDifferentEnumMemberCountsAreNotEquivalent()
        {
            var firstEnum = InputFactory.StringEnum("Status", [("Ready", "ready")]);
            var secondEnum = InputFactory.StringEnum("Status", [("Ready", "ready"), ("Pending", "pending")]);
            var firstInput = InputFactory.Model("FirstInput", properties: [InputFactory.Property("status", firstEnum)]);
            var secondInput = InputFactory.Model("SecondInput", properties: [InputFactory.Property("status", secondEnum)]);
            var mappedType = new CSharpType(typeof(Exception));

            Assert.That(ModelBaseTypeCompatibility.AreMappedContractsEquivalent(
                new SystemObjectModelProvider(mappedType, firstInput),
                new SystemObjectModelProvider(mappedType, secondInput)), Is.False);
        }

        [Test]
        public async Task BackCompat_MappedContractsWithInputHierarchiesAreNotEquivalent()
        {
            var firstBase = InputFactory.Model(
                "FirstBase",
                properties: [InputFactory.Property("first", InputPrimitiveType.String)]);
            var secondBase = InputFactory.Model(
                "SecondBase",
                properties: [InputFactory.Property("second", InputPrimitiveType.String)]);
            var firstInput = InputFactory.Model("FirstInput", properties: [], baseModel: firstBase);
            var secondInput = InputFactory.Model("SecondInput", properties: [], baseModel: secondBase);

            await MockHelpers.LoadMockGeneratorAsync(inputModelTypes: [firstBase, secondBase, firstInput, secondInput]);

            var mappedType = new CSharpType(typeof(Exception));
            Assert.That(ModelBaseTypeCompatibility.AreMappedContractsEquivalent(
                new SystemObjectModelProvider(mappedType, firstInput),
                new SystemObjectModelProvider(mappedType, secondInput)), Is.False);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationSelectsSoleCompatibleMappedCandidate()
        {
            var compatibleMappedInput = InputFactory.Model(
                "CompatibleMappedInput",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var incompatibleMappedInput = InputFactory.Model(
                "IncompatibleMappedInput",
                properties: [InputFactory.Property("other", InputPrimitiveType.String)]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == compatibleMappedInput || input == incompatibleMappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [compatibleMappedInput, incompatibleMappedInput, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual(nameof(Exception), provider.BaseType?.Name,
                "An incompatible mapping to the same CLR type must not hide the sole compatible contract");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsMappedPropertiesMissingFromCurrentBase()
        {
            var mappedInput = InputFactory.Model(
                "MappedInput",
                properties: [InputFactory.Property("stale", InputPrimitiveType.String)]);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == mappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [mappedInput, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "Restoration must not reintroduce mapped wire properties absent from the current base");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsMappedPropertyShapeMismatch()
        {
            var mappedInput = InputFactory.Model(
                "MappedInput",
                properties: [InputFactory.Property("id", InputPrimitiveType.Int32)]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == mappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [mappedInput, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "Restoration must not displace a current base property with an incompatible mapped shape");
        }

        [Test]
        public async Task BackCompat_DownstreamMappedBaseRejectsAdditionalProperties()
        {
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [],
                additionalProperties: InputPrimitiveType.String);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [currentBase, derivedModel],
                createLastContractModelBase: (previousBase, _) => previousBase.Name == nameof(Exception)
                    ? new CSharpType(typeof(Exception))
                    : null,
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_LastContractMappedBaseCanBeProvidedByDownstreamGenerator)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "Restoration must not drop additional-properties behavior from the displaced current base");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsMappedAdditionalPropertiesMismatch()
        {
            var mappedInput = InputFactory.Model(
                "MappedInput",
                properties: [],
                additionalProperties: InputPrimitiveType.String);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == mappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [mappedInput, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "A mapped base must not introduce additional-properties behavior absent from the current base");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsDuplicateAdditionalPropertiesOwnership()
        {
            var mappedInput = InputFactory.Model(
                "MappedInput",
                properties: [],
                additionalProperties: InputPrimitiveType.String);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [],
                additionalProperties: InputPrimitiveType.String);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == mappedInput
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [mappedInput, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.IsNull(provider.BaseType,
                "The derived model and restored mapped base must not both own additional-properties state");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsInvalidMappedBase()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: []);
            var mappedStruct = new CSharpType("PreviousBase", "Sample.Models", true, false, null, [], true, true);

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(mappedStruct, input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.IsNull(provider.BaseType);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsMappedEncodingChange()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties:
                [
                    InputFactory.Property(
                        "items",
                        InputFactory.Array(InputPrimitiveType.String),
                        encode: ArrayKnownEncoding.CommaDelimited)
                ]);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties:
                [
                    InputFactory.Property(
                        "items",
                        InputFactory.Array(InputPrimitiveType.String),
                        encode: ArrayKnownEncoding.PipeDelimited)
                ]);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.IsNull(provider.BaseType);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsCandidateWithEffectiveBase()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new BuildBaseTypeOverridingModelProvider(input, new CSharpType(typeof(Exception)))
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsDerivedMappedPropertyCollision()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.Int32))],
                baseModel: currentBase);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationAllowsRequiredRedeclarationOfCurrentBaseProperty()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isReadOnly: true)]);
            var currentBase = InputFactory.Model(
                "CurrentBase",
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isReadOnly: true)]);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true, isReadOnly: true)],
                baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(new CSharpType(typeof(Exception)), input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.That(provider.BaseType?.Name, Is.EqualTo(nameof(Exception)));
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsPolymorphicCandidate()
        {
            var variant = InputFactory.Model("Variant", discriminatedKind: "variant", properties: []);
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("kind", InputPrimitiveType.String, isDiscriminator: true)],
                discriminatedModels: new Dictionary<string, InputModelType> { ["variant"] = variant });
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, variant, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsMappedClrWireMismatch()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("shared", InputPrimitiveType.String, serializedName: "oldShared")]);
            var derivedModel = InputFactory.Model(
                "DerivedModel",
                properties: [InputFactory.Property("shared", InputPrimitiveType.String, serializedName: "newShared")]);
            var mappedType = new CSharpType(typeof(Exception));

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == previousBase
                    ? new SystemObjectModelProvider(mappedType, input)
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesMappedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.IsNull(provider.BaseType);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsCurrentEffectiveBase()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                createModelCore: input => input == currentBase
                    ? new BuildBaseTypeOverridingModelProvider(input, new CSharpType(typeof(Exception)))
                    : new ModelProvider(input),
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationHonorsApiCompatSuppression()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);
            var baseline = ApiCompatBaseline.Parse(
                ["TypesMustExist: Type 'Sample.Models.PreviousBase' does not exist"]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)),
                apiCompatBaseline: baseline);

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationKeepsPromotedCurrentBase()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: [], baseModel: previousBase);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_BaseTypeChangePreservesGeneratedRootBase)));

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name);
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsGeneratedBaseMissingShippedProperty()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "A generated base missing a shipped public property must not be restored");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsGeneratedBaseMissingShippedMethod()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "A generated base missing a shipped public method must not be restored");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsGeneratedBaseMissingShippedField()
        {
            var previousBase = InputFactory.Model("PreviousBase", properties: []);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "A generated base missing a shipped public field must not be restored");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsGeneratedBaseWithChangedAccessor()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String, isReadOnly: true)]);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "A generated base with a changed public property accessor must not be restored");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationAllowsOptionalReferenceNullabilityDifference()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("PreviousBase", provider.BaseType?.Name,
                "Missing Roslyn top-level nullable metadata must not block an otherwise compatible base");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsGeneratedBaseWithNewRequiredProperty()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("id", InputPrimitiveType.String, isRequired: true)
                ]);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "A generated base with a new required constructor property must not be restored");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationRejectsGeneratedBaseWithPropertyBecomingRequired()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var currentBase = InputFactory.Model("CurrentBase", properties: []);
            var derivedModel = InputFactory.Model("DerivedModel", properties: [], baseModel: currentBase);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, currentBase, derivedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var provider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(model => model.Name == "DerivedModel");

            Assert.AreEqual("CurrentBase", provider.BaseType?.Name,
                "A generated base property becoming required must not replace a shipped parameterless constructor");
        }

        [Test]
        public async Task BackCompat_BaseTypeRestorationSkipsUnsupportedCases()
        {
            var previousBase = InputFactory.Model(
                "PreviousBase",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var customizedDerived = InputFactory.Model("CustomizedDerived", properties: []);
            var collisionDerived = InputFactory.Model(
                "CollisionDerived",
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var memberCurrentBase = InputFactory.Model(
                "MemberCurrentBase",
                properties: [InputFactory.Property("location", InputPrimitiveType.String)]);
            var memberBaseDerived = InputFactory.Model(
                "MemberBaseDerived",
                properties: [],
                baseModel: memberCurrentBase);
            var customizedCurrentBase = InputFactory.Model("CustomizedCurrentBase", properties: []);
            var customBaseDerived = InputFactory.Model(
                "CustomBaseDerived",
                properties: [],
                baseModel: customizedCurrentBase);
            var unavailableDerived = InputFactory.Model("UnavailableDerived", properties: []);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [previousBase, customizedDerived, collisionDerived, memberCurrentBase, memberBaseDerived, customizedCurrentBase, customBaseDerived, unavailableDerived],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Current"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("LastContract"));
            using var emitterStream = new MemoryStream();
            using var emitter = new Emitter(emitterStream);
            mockGenerator.Setup(generator => generator.Emitter).Returns(emitter);

            var providers = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().ToArray();
            Assert.Multiple(() =>
            {
                Assert.AreEqual("CustomBase", providers.Single(p => p.Name == "CustomizedDerived").BaseType?.Name);
                Assert.IsNull(providers.Single(p => p.Name == "CollisionDerived").BaseType);
                Assert.AreEqual("MemberCurrentBase", providers.Single(p => p.Name == "MemberBaseDerived").BaseType?.Name,
                    "A current base that contributes members must remain authoritative");
                Assert.AreEqual("CustomizedCurrentBase", providers.Single(p => p.Name == "CustomBaseDerived").BaseType?.Name,
                    "A current base with custom code must remain authoritative");
            });

            _ = providers.Single(p => p.Name == "UnavailableDerived").BaseType;
            _ = providers.Single(p => p.Name == "UnavailableDerived").BaseType;
            emitterStream.Position = 0;
            using var reader = new StreamReader(emitterStream, Encoding.UTF8, leaveOpen: true);
            var output = await reader.ReadToEndAsync();
            Assert.Multiple(() =>
            {
                Assert.That(output.Split("UnavailableDerived", StringSplitOptions.None).Length - 1, Is.EqualTo(1),
                    "Repeated null base-type evaluation must not emit duplicate diagnostics for the same model");
                Assert.That(output, Does.Contain("automatic restoration is limited"));
                Assert.That(output, Does.Contain("\"severity\":\"warning\""));
            });
        }

        [Test]
        public void BuildBaseType()
        {
            var inputDerived = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Input, properties: []);
            var inputBase = InputFactory.Model("baseModel", usage: InputModelTypeUsage.Input, properties: [], derivedModels: [inputDerived]);

            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputBase);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputDerived);

            Assert.AreEqual(baseModel!.Type, derivedModel!.Type.BaseType);
        }

        [Test]
        public void OverridingBuildBaseType_AutoResolvesBaseModelProviderForGeneratedModel()
        {
            var inputBase = InputFactory.Model("baseModel", usage: InputModelTypeUsage.Input, properties: []);
            var inputDerived = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Input, properties: []);
            ModelProvider? baseProvider = null;
            MockHelpers.LoadMockGenerator(createModelCore: input =>
            {
                if (input == inputBase)
                {
                    return baseProvider = new ModelProvider(input);
                }
                if (input == inputDerived)
                {
                    return new BuildBaseTypeOverridingModelProvider(input, baseProvider!.Type);
                }
                return null;
            });

            var actualBase = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputBase);
            var actualDerived = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputDerived);

            Assert.IsNotNull(actualBase);
            Assert.IsNotNull(actualDerived);
            Assert.AreEqual(actualBase!.Type, actualDerived!.BaseType);
            Assert.AreSame(actualBase, actualDerived.BaseModelProvider);
        }

        [Test]
        public void OverridingBuildBaseType_AutoResolvesBaseModelProviderToNullForFrameworkType()
        {
            var inputDerived = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Input, properties: []);
            var frameworkBase = new CSharpType(typeof(InvalidOperationException));
            MockHelpers.LoadMockGenerator(createModelCore: input =>
                input == inputDerived ? new BuildBaseTypeOverridingModelProvider(input, frameworkBase) : null);

            var actualDerived = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputDerived);

            Assert.IsNotNull(actualDerived);
            Assert.AreEqual(frameworkBase, actualDerived!.BaseType);
            Assert.IsNull(actualDerived.BaseModelProvider);
        }

        [Test]
        public void BaseModelProvider_DefaultResolvesViaCSharpTypeMap()
        {
            var inputBase = InputFactory.Model("baseModel", usage: InputModelTypeUsage.Input, properties: []);
            var inputDerived = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Input, properties: [], baseModel: inputBase);

            var derivedProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputDerived);
            Assert.IsNotNull(derivedProvider);
            Assert.IsNotNull(derivedProvider!.BaseModelProvider);
            Assert.AreEqual(derivedProvider.BaseModelProvider!.Type, derivedProvider.BaseType);
        }

        [Test]
        public void BaseModelProvider_NullWhenNoBase()
        {
            var inputModel = InputFactory.Model("standaloneModel", usage: InputModelTypeUsage.Input, properties: []);
            var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.IsNotNull(modelProvider);
            Assert.IsNull(modelProvider!.BaseType);
            Assert.IsNull(modelProvider.BaseModelProvider);
        }

        [Test]
        public void OverridingBuildBaseType_AutoResolvesBaseModelProviderToNullForNonModelTypeProvider()
        {
            var inputDerived = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Input, properties: []);
            var nonModelTypeProvider = new NonModelTypeProvider();
            MockHelpers.LoadMockGenerator(createModelCore: input =>
                input == inputDerived ? new BuildBaseTypeOverridingModelProvider(input, nonModelTypeProvider.Type) : null);
            CodeModelGenerator.Instance.TypeFactory.CSharpTypeMap[nonModelTypeProvider.Type] = nonModelTypeProvider;

            var actualDerived = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputDerived);

            Assert.IsNotNull(actualDerived);
            Assert.AreEqual(nonModelTypeProvider.Type, actualDerived!.BaseType);
            Assert.IsNull(actualDerived.BaseModelProvider);
        }

        private class NonModelTypeProvider : TypeProvider
        {
            protected override string BuildRelativeFilePath() => ".";
            protected override string BuildName() => "NonModelBase";
            protected override string BuildNamespace() => "Custom.Namespace";
        }

        private class BuildBaseTypeOverridingModelProvider : ModelProvider
        {
            private readonly CSharpType? _redirectedBaseType;

            public BuildBaseTypeOverridingModelProvider(InputModelType inputModel, CSharpType? redirectedBaseType) : base(inputModel)
            {
                _redirectedBaseType = redirectedBaseType;
            }

            protected override CSharpType? BuildBaseType() => _redirectedBaseType;
        }

        // Regression: custom code (such as an inheritable system base model) can produce a base
        // ModelProvider chain that cycles back on itself. Base-model traversal during constructor,
        // field, and raw-data discovery must terminate instead of recursing infinitely.
        [Test]
        public void BaseModelProviderCycleDoesNotRecurseInfinitely()
        {
            var inputA = InputFactory.Model(
                "ModelA",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json | InputModelTypeUsage.Output,
                properties: [InputFactory.Property("aProp", InputPrimitiveType.String, isRequired: true)]);
            var inputB = InputFactory.Model(
                "ModelB",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json | InputModelTypeUsage.Output,
                properties: [InputFactory.Property("bProp", InputPrimitiveType.String, isRequired: true)]);
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputA, inputB]);

            var modelA = new CyclicBaseModelProvider(inputA);
            var modelB = new CyclicBaseModelProvider(inputB);

            // Wire the base-model providers into a cycle: A -> B -> A.
            modelA.CyclicBase = modelB;
            modelB.CyclicBase = modelA;

            Assert.AreSame(modelB, modelA.BaseModelProvider);
            Assert.AreSame(modelA, modelB.BaseModelProvider);

            // Each of these walks the base-model chain and previously stack-overflowed on a cycle.
            Assert.DoesNotThrow(() => _ = modelA.FullConstructor);
            Assert.DoesNotThrow(() => _ = modelA.Constructors);
            Assert.DoesNotThrow(() => _ = modelA.Fields);
        }

        private sealed class CyclicBaseModelProvider : ModelProvider
        {
            public CyclicBaseModelProvider(InputModelType inputModel) : base(inputModel)
            {
            }

            public ModelProvider? CyclicBase { get; set; }

            protected override ModelProvider? BuildBaseModelProvider() => CyclicBase;
        }

        [Test]
        public void BuildModelAsStruct()
        {
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("requiredString", InputPrimitiveType.String, isRequired: true),
                InputFactory.Property("OptionalInt", InputPrimitiveType.Int32)
            };

            MockHelpers.LoadMockGenerator(createCSharpTypeCore: (InputType inputType) =>
            {
                // Lookup the inputType in the list and return the corresponding CSharpType
                var inputModelProperty = properties.Where(prop => prop.Type.Name == inputType.Name).FirstOrDefault();
                if (inputModelProperty != null)
                {
                    return GetCSharpType(inputModelProperty.Type);
                }
                else
                {
                    throw new ArgumentException("Unsupported input type.");
                }
            });

            var inputModel = InputFactory.Model("TestModel", properties: properties, modelAsStruct: true);

            var modelTypeProvider = new ModelProvider(inputModel);
            Assert.AreEqual(TypeSignatureModifiers.Public | TypeSignatureModifiers.Struct | TypeSignatureModifiers.Partial | TypeSignatureModifiers.ReadOnly, modelTypeProvider.DeclarationModifiers);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void TestBuildFields(bool containsMixedAdditionalProperties, bool modelAsStruct)
        {
            InputType? additionalProperties = containsMixedAdditionalProperties
                ? InputFactory.Union([InputPrimitiveType.Float64, InputPrimitiveType.Int64, InputPrimitiveType.String])
                : null;
            var inputModel = InputFactory.Model("TestModel", properties: [], additionalProperties: additionalProperties, modelAsStruct: modelAsStruct);
            var modelTypeProvider = new ModelProvider(inputModel);
            var fields = modelTypeProvider.Fields;

            Assert.IsNotNull(fields);

            if (containsMixedAdditionalProperties)
            {
                Assert.AreEqual(4, fields.Count);
                ValidateAdditionalPropertiesField(fields[0], modelAsStruct);
                Assert.AreEqual("_additionalDoubleProperties", fields[1].Name);
                Assert.AreEqual(new CSharpType(typeof(IDictionary<string, double>)), fields[1].Type);
                Assert.AreEqual("_additionalInt64Properties", fields[2].Name);
                Assert.AreEqual(new CSharpType(typeof(IDictionary<string, long>)), fields[2].Type);
                Assert.AreEqual("_additionalStringProperties", fields[3].Name);
                Assert.AreEqual(new CSharpType(typeof(IDictionary<string, string>)), fields[3].Type);
            }
            else
            {
                ValidateAdditionalPropertiesField(fields[0], modelAsStruct);
            }
        }

        private static void ValidateAdditionalPropertiesField(FieldProvider field, bool isStruct)
        {
            Assert.AreEqual("_additionalBinaryDataProperties", field.Name);
            Assert.IsTrue(field.Modifiers.HasFlag(FieldModifiers.Private));
            Assert.AreEqual(!isStruct, field.Modifiers.HasFlag(FieldModifiers.Protected));
            Assert.IsTrue(field.Modifiers.HasFlag(FieldModifiers.ReadOnly));
            Assert.AreEqual(new CSharpType(typeof(IDictionary<string, BinaryData>)), field.Type);
        }

        [TestCaseSource(nameof(BuildAdditionalPropertiesTestCases))]
        public void TestBuildAdditionalProperties(
            InputModelType inputModel,
            bool isUnverifiableType,
            int expectedPropertyCount)
        {
            var modelTypeProvider = new ModelProvider(inputModel);

            var additionalPropertiesProps = modelTypeProvider.Properties.Where(f => f.Name.StartsWith("Additional")).ToList();
            Assert.AreEqual(expectedPropertyCount, additionalPropertiesProps.Count);

            foreach (var additionalPropertiesProp in additionalPropertiesProps)
            {
                var additionalPropertiesType = additionalPropertiesProp!.Type;
                Assert.IsTrue(additionalPropertiesType.IsDictionary);

                if (isUnverifiableType)
                {
                    Assert.AreEqual(new CSharpType(typeof(IDictionary<string, BinaryData>)), additionalPropertiesType);
                }
                if (!inputModel.Usage.HasFlag(InputModelTypeUsage.Input))
                {
                    Assert.IsTrue(additionalPropertiesType.IsReadOnlyDictionary);
                    // validate the assignment
                    var body = additionalPropertiesProp.Body as ExpressionPropertyBody;
                    Assert.NotNull(body);
                    Assert.IsTrue(body!.Getter.ToDisplayString().StartsWith(
                        "new global::System.Collections.ObjectModel.ReadOnlyDictionary<string,"));
                }
            }
        }

        [Test]
        public void UnverifiableAdditionalPropertyTypeIsMetadataOnly()
        {
            var valueModel = InputFactory.Model("ValueModel");
            var dictionaryModel = new ModelProvider(
                InputFactory.Model(
                    "DictionaryModel",
                    properties: [],
                    additionalProperties: valueModel));

            var valueType = dictionaryModel.Properties
                .Single(property => property.IsAdditionalProperties)
                .Type
                .ElementType;

            Assert.IsTrue(valueType.IsUnion);
            Assert.AreEqual(UnionItemTypeReferenceKind.MetadataOnly, valueType.UnionItemTypeReferenceKind);
            Assert.AreEqual("ValueModel", valueType.UnionItemTypes.Single().Name);
        }

        [Test]
        public void TestAdditionalPropertiesPropertyNamesAndAccessors()
        {
            // model with multiple additional properties
            var inputModelWithMultipleAp = InputFactory.Model(
                "TestModel",
                properties: [],
                additionalProperties: InputFactory.Union([InputPrimitiveType.String, InputPrimitiveType.Int32]));
            var modelWithMultipleAp = new ModelProvider(inputModelWithMultipleAp);
            var additionalProperties1 = modelWithMultipleAp.Properties.Where(f => f.Name.StartsWith("Additional")).ToList();

            Assert.AreEqual(2, additionalProperties1.Count);
            // validate modifiers
            Assert.IsTrue(additionalProperties1[0]!.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsTrue(additionalProperties1[1]!.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            // validate names
            Assert.AreEqual("AdditionalProperties", additionalProperties1[0].Name);
            Assert.AreEqual("AdditionalInt32Properties", additionalProperties1[1].Name);
            // validate getters
            var stringAdditionalPropertyGetter = additionalProperties1[0]!.Body as ExpressionPropertyBody;
            Assert.NotNull(stringAdditionalPropertyGetter);
            Assert.IsTrue(stringAdditionalPropertyGetter!.Getter.ToDisplayString().Equals("_additionalStringProperties"));
            var int32AdditionalPropertyGetter = additionalProperties1[1]!.Body as ExpressionPropertyBody;
            Assert.NotNull(int32AdditionalPropertyGetter);
            Assert.IsTrue(int32AdditionalPropertyGetter!.Getter.ToDisplayString().Equals("_additionalInt32Properties"));

            // model with single additional property
            var inputModelWithSingleAp = InputFactory.Model(
                "TestModel",
                properties: [],
                additionalProperties: InputPrimitiveType.String);
            var modelWithSingleAp = new ModelProvider(inputModelWithSingleAp);
            var additionalProperties2 = modelWithSingleAp.Properties.Where(f => f.Name.StartsWith("Additional")).ToList();

            Assert.AreEqual(1, additionalProperties2.Count);
            // validate modifiers
            Assert.IsTrue(additionalProperties2[0]!.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            // validate names
            Assert.AreEqual("AdditionalProperties", additionalProperties2[0].Name);
            // validate getters
            var singleAdditionalPropertyGetter = additionalProperties2[0]!.Body as ExpressionPropertyBody;
            Assert.NotNull(singleAdditionalPropertyGetter);
            Assert.IsTrue(singleAdditionalPropertyGetter!.Getter.ToDisplayString().Equals("_additionalStringProperties"));

            // model with no additional properties
            var inputModelWithNoAp = InputFactory.Model("TestModel", properties: []);
            var modelWithNoAp = new ModelProvider(inputModelWithNoAp);
            var additionalProperties3 = modelWithNoAp.Properties.Where(f => f.Name.StartsWith("Additional")).ToList();
            Assert.AreEqual(0, additionalProperties3.Count);

        }

        public static IEnumerable<TestCaseData> BuildAdditionalPropertiesTestCases
        {
            get
            {
                // verifiable type
                yield return new TestCaseData(InputFactory.Model("TestModel", properties: [], additionalProperties: InputPrimitiveType.String), false, 1);
                yield return new TestCaseData(InputFactory.Model("TestModel", properties: [], additionalProperties: InputFactory.Array(InputPrimitiveType.String)), false, 1);
                yield return new TestCaseData(InputFactory.Model("TestModel", properties: [], additionalProperties: InputFactory.Dictionary(InputPrimitiveType.String)), false, 1);
                yield return new TestCaseData(InputFactory.Model("TestModel", properties: [], additionalProperties: InputFactory.Union([InputPrimitiveType.String, InputPrimitiveType.Int32])), false, 2);
                yield return new TestCaseData(InputFactory.Model("TestModel", properties: [], additionalProperties: InputFactory.Union([InputPrimitiveType.String, InputPrimitiveType.Int32, InputFactory.Model("foo")])), false, 3);
                // output model
                yield return new TestCaseData(InputFactory.Model("TestModel", usage: InputModelTypeUsage.Output, properties: [], additionalProperties: InputPrimitiveType.String), false, 1);

                // non-verifiable type
                yield return new TestCaseData(InputFactory.Model("TestModel", properties: [], additionalProperties: InputPrimitiveType.Any), true, 1);
                yield return new TestCaseData(InputFactory.Model("TestModel", properties: [], additionalProperties: InputFactory.Model("foo")), true, 1);
            }
        }

        [Test]
        public void DuplicatePropertyHasVirtualAndOverrideKeyword()
        {
            MockHelpers.LoadMockGenerator();
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedProp = derivedModel!.Properties[0];
            var baseProp = baseModel!.Properties[0];

            Assert.AreEqual(baseProp.Name, derivedProp.Name);
            Assert.AreEqual(baseProp.Type, derivedProp.Type);
            Assert.IsNotNull(baseProp.WireInfo);
            Assert.IsNotNull(derivedProp.WireInfo);
            Assert.AreEqual(baseProp.WireInfo!.IsRequired, derivedProp.WireInfo!.IsRequired);
            Assert.IsTrue(baseProp.Modifiers.HasFlag(MethodSignatureModifiers.Virtual));
            Assert.IsTrue(derivedProp.Modifiers.HasFlag(MethodSignatureModifiers.Override));
            Assert.IsFalse(baseProp.Modifiers.HasFlag(MethodSignatureModifiers.Override));
            Assert.IsFalse(derivedProp.Modifiers.HasFlag(MethodSignatureModifiers.Virtual));
        }

        [Test]
        public void OptionalityChangeNarrowPropertyHasNewKeyword()
        {
            MockHelpers.LoadMockGenerator();
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String, isRequired: true)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedProp = derivedModel!.Properties[0];
            var baseProp = baseModel!.Properties[0];
            Assert.AreEqual(baseProp.Name, derivedProp.Name);
            Assert.IsTrue(baseProp.Type.Equals(derivedProp.Type, ignoreNullable: true));
            Assert.IsNotNull(baseProp.WireInfo);
            Assert.IsNotNull(derivedProp.WireInfo);
            Assert.IsFalse(baseProp.WireInfo!.IsRequired);
            Assert.IsTrue(derivedProp.WireInfo!.IsRequired);
            Assert.IsTrue(derivedProp.Modifiers.HasFlag(MethodSignatureModifiers.New));
            Assert.IsFalse(baseProp.Modifiers.HasFlag(MethodSignatureModifiers.Virtual));
            Assert.IsFalse(baseProp.Modifiers.HasFlag(MethodSignatureModifiers.New));
            Assert.IsFalse(derivedProp.Modifiers.HasFlag(MethodSignatureModifiers.Override));
        }

        [Test]
        public void TypeChangeNarrowPropertyHasNewKeyWord()
        {
            MockHelpers.LoadMockGenerator();
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.Int32)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.Int64)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedProp = derivedModel!.Properties[0];
            var baseProp = baseModel!.Properties[0];
            Assert.AreEqual(baseProp.Name, derivedProp.Name);
            Assert.IsFalse(baseProp.Type.Equals(derivedProp.Type, ignoreNullable: true));
            Assert.IsNotNull(baseProp.WireInfo);
            Assert.IsNotNull(derivedProp.WireInfo);
            Assert.AreEqual(baseProp.WireInfo!.IsRequired, derivedProp.WireInfo!.IsRequired);
            Assert.IsTrue(derivedProp.Modifiers.HasFlag(MethodSignatureModifiers.New));
            Assert.IsFalse(baseProp.Modifiers.HasFlag(MethodSignatureModifiers.Virtual));
            Assert.IsFalse(baseProp.Modifiers.HasFlag(MethodSignatureModifiers.New));
            Assert.IsFalse(derivedProp.Modifiers.HasFlag(MethodSignatureModifiers.Override));
        }

        [Test]
        public void BaseHasFieldWhenPropertyIsNarrowed()
        {
            MockHelpers.LoadMockGenerator();
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.Int32)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.Int64)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var baseField = baseModel!.Fields.FirstOrDefault(f => f.Name == "_prop1");
            Assert.IsNotNull(baseField);
            Assert.AreEqual(new CSharpType(typeof(long)), baseField!.Type);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Protected, baseField.Modifiers);
        }

        [Test]
        public void DerivedUsesExpressionBodyPropertyWhenNarrowed()
        {
            MockHelpers.LoadMockGenerator();
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.Int32)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.Int64)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedProp = derivedModel!.Properties[0];
            Assert.IsNotNull(derivedProp);
            var expressionBody = derivedProp.Body as ExpressionPropertyBody;
            Assert.IsNotNull(expressionBody);
            Assert.IsTrue(expressionBody!.Getter.ToDisplayString().Contains("_prop1 ?? default"));
            Assert.IsTrue(expressionBody.HasSetter);
            Assert.IsTrue(expressionBody.Setter!.ToDisplayString().Contains("_prop1 = value"));
        }

        [Test]
        public void DerivedExpressionBodyDoesNotHaveSetterWhenNarrowed()
        {
            MockHelpers.LoadMockGenerator();
            var derivedInputModel = InputFactory.Model("derivedModel", usage: InputModelTypeUsage.Output, properties: [InputFactory.Property("prop1", InputPrimitiveType.Int32, isReadOnly: true)]);
            var baseInputModel = InputFactory.Model("baseModel", usage: InputModelTypeUsage.Output, properties: [InputFactory.Property("prop1", InputPrimitiveType.Int64, isReadOnly: true)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedProp = derivedModel!.Properties[0];
            Assert.IsNotNull(derivedProp);
            var expressionBody = derivedProp.Body as ExpressionPropertyBody;
            Assert.IsNotNull(expressionBody);
            Assert.IsTrue(expressionBody!.Getter.ToDisplayString().Contains("_prop1 ?? default"));
            Assert.IsFalse(expressionBody.HasSetter);
            Assert.IsNull(expressionBody.Setter);
        }

        [Test]
        public void InitCtorShouldAssignBaseFieldDerivedRequired()
        {
            MockHelpers.LoadMockGenerator();
            var enumType = InputFactory.StringEnum("enumType", [("value1", "value1")]);
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", enumType, isRequired: true)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedCtor = derivedModel!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(derivedCtor);
            var baseField = baseModel!.Fields.FirstOrDefault(f => f.Name == "_prop1");
            Assert.IsNotNull(baseField);
            Assert.AreEqual(new CSharpType(typeof(string)), baseField!.Type);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Protected, baseField.Modifiers);
            var statements = derivedCtor!.BodyStatements as MethodBodyStatements;
            Assert.IsNotNull(statements);
            Assert.IsTrue(statements!.Statements.Any(s => s.ToDisplayString().Contains("_prop1 =")));
            var initializer = derivedCtor.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsTrue(initializer!.IsBase);
            foreach (var arg in initializer.Arguments)
            {
                Assert.IsFalse(arg.ToDisplayString().Contains("prop1"));
            }
        }

        [Test]
        public void SerializationCtorShouldNotAssignBaseFieldDerivedRequired()
        {
            MockHelpers.LoadMockGenerator();
            var enumType = InputFactory.StringEnum("enumType", [("value1", "value1")]);
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", enumType, isRequired: true)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var serializationCtor = derivedModel!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(serializationCtor);
            var baseField = baseModel!.Fields.FirstOrDefault(f => f.Name == "_prop1");
            Assert.IsNotNull(baseField);
            Assert.AreEqual(new CSharpType(typeof(string)), baseField!.Type);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Protected, baseField.Modifiers);
            var statements = serializationCtor!.BodyStatements as MethodBodyStatements;
            Assert.IsNotNull(statements);
            Assert.IsFalse(statements!.Statements.Any(s => s.ToDisplayString().Contains("_prop1 =")));
            var initializer = serializationCtor.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsTrue(initializer!.IsBase);
            Assert.AreEqual("prop1.ToSerialString()", initializer.Arguments[0].ToDisplayString());
        }

        [Test]
        public void InitCtorShouldNotAssignBaseFieldBothRequired()
        {
            MockHelpers.LoadMockGenerator();
            var enumType = InputFactory.StringEnum("enumType", [("value1", "value1")]);
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", enumType, isRequired: true)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String, isRequired: true)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedCtor = derivedModel!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(derivedCtor);
            var baseField = baseModel!.Fields.FirstOrDefault(f => f.Name == "_prop1");
            Assert.IsNotNull(baseField);
            Assert.AreEqual(new CSharpType(typeof(string)), baseField!.Type);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Protected, baseField.Modifiers);
            var statements = derivedCtor!.BodyStatements as MethodBodyStatements;
            Assert.IsNotNull(statements);
            Assert.IsFalse(statements!.Statements.Any(s => s.ToDisplayString().Contains("_prop1 =")));
        }

        [Test]
        public void SerializationCtorShouldNotAssignBaseField()
        {
            MockHelpers.LoadMockGenerator();
            var enumType = InputFactory.StringEnum("enumType", [("value1", "value1")]);
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", enumType)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedCtor = derivedModel!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(derivedCtor);
            var baseField = baseModel!.Fields.FirstOrDefault(f => f.Name == "_prop1");
            Assert.IsNotNull(baseField);
            Assert.AreEqual(new CSharpType(typeof(string)), baseField!.Type);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Protected, baseField.Modifiers);
            var statements = derivedCtor!.BodyStatements as MethodBodyStatements;
            Assert.IsNotNull(statements);
            Assert.IsFalse(statements!.Statements.Any(s => s.ToDisplayString().Contains("_prop1 =")));
        }

        [Test]
        public void SerializationCtorShouldNotDuplicateBaseProperties()
        {
            MockHelpers.LoadMockGenerator();

            // Updated to use StringEnum with collection expression for values
            var enumType = InputFactory.StringEnum(
                "enumType",
                [("value1", "value1")]
            );
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", enumType)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var serializationCtor = derivedModel!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(serializationCtor);
            Assert.AreEqual(2, serializationCtor!.Signature.Parameters.Count);
        }

        [Test]
        public void SerializationCtorInitializerHasToStringForEnumParam()
        {
            MockHelpers.LoadMockGenerator();

            // Updated to use StringEnum with collection expression for values
            var enumType = InputFactory.StringEnum(
                "enumType",
                [("value1", "value1")],
                isExtensible: true
            );
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", enumType)]);
            var baseInputModel = InputFactory.Model("baseModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)], derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var serializationCtor = derivedModel!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(serializationCtor);
            var initializer = serializationCtor!.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsTrue(initializer!.IsBase);
            Assert.AreEqual("prop1?.ToString()", initializer.Arguments[0].ToDisplayString());
        }

        [Test]
        public void InitCtorInitializerShouldHaveCorrectParamName()
        {
            MockHelpers.LoadMockGenerator();
            var derivedInputModel = InputFactory.Model("derivedModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.Int32, isRequired: true)]);
            var baseInputModel = InputFactory.Model(
                "baseModel",
                properties:
                [
                    InputFactory.Property("baseOnlyProp", InputPrimitiveType.Any, isRequired: true),
                    InputFactory.Property("prop1", InputPrimitiveType.Int64)
                ],
                derivedModels: [derivedInputModel]);
            var derivedModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(derivedInputModel);
            var baseModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(baseInputModel);

            Assert.IsNotNull(derivedModel);
            Assert.IsNotNull(baseModel);

            var derivedCtor = derivedModel!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(derivedCtor);
            Assert.AreEqual(2, derivedCtor!.Signature.Parameters.Count);
            var initializer = derivedCtor.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsTrue(initializer!.IsBase);
            Assert.AreEqual("baseOnlyProp", initializer.Arguments[0].ToDisplayString());
        }

        [Test]
        public void TestBuildModelWithNonBodyPropertyKinds()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model(
               "ModelWithNonBodyPropertyKinds",
               properties:
               [
                    InputFactory.Property("foo", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true),
                    InputFactory.Property("cat", InputPrimitiveType.String, serializedName: "x-cat", isRequired: true, isHttpMetadata: true),
                    InputFactory.Property("bird", InputPrimitiveType.String, isRequired : true, isHttpMetadata : true),
                    InputFactory.Property("snake", InputFactory.StringEnum("snake", [("value", "value")], isExtensible: true), isRequired: true, isReadOnly: true, isHttpMetadata: true),
                    InputFactory.Property("bar", InputPrimitiveType.Int32, isRequired: true)
               ]);
            var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.IsNotNull(modelProvider);

            var primaryCtor = modelProvider!.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(primaryCtor);
            Assert.AreEqual(4, primaryCtor!.Signature.Parameters.Count);

            var properties = modelProvider.Properties;
            Assert.IsNotNull(properties);
            Assert.AreEqual(5, properties.Count);

            // validate snake
            var snake = properties.FirstOrDefault(p => p.Name.Equals("Snake"));
            Assert.IsNotNull(snake);
            var snakeBody = snake!.Body;
            Assert.IsNotNull(snakeBody);
            Assert.IsFalse(snakeBody!.HasSetter);
        }

        [Test]
        public void XmlDocsAreWritten()
        {
            MockHelpers.LoadMockGenerator(includeXmlDocs: true);
            var inputModel = InputFactory.Model(
                "TestModel",
                properties: [InputFactory.Property("prop1", InputPrimitiveType.String, doc: "This is prop1")]);
            var modelTypeProvider = new ModelProvider(inputModel);
            var writer = new TypeProviderWriter(modelTypeProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_ReadOnlyCollectionPropertiesAreRetained()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String)),
                    InputFactory.Property("moreItems", InputFactory.Dictionary(InputPrimitiveType.String))
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var itemsProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Items");
            Assert.IsNotNull(itemsProperty);
            Assert.IsTrue(itemsProperty!.Type.Equals(typeof(IReadOnlyList<string>)));

            var moreItemsProperty = modelProvider.Properties.FirstOrDefault(p => p.Name == "MoreItems");
            Assert.IsNotNull(moreItemsProperty);
            Assert.IsTrue(moreItemsProperty!.Type.Equals(typeof(IReadOnlyDictionary<string, string>)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task BackCompat_ReadOnlyCollectionModelPropertiesAreRetained(bool useStruct)
        {
            var elementModel = InputFactory.Model(
                "ElementModel",
                modelAsStruct: useStruct,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String)
                ]);
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("items", InputFactory.Array(elementModel)),
                    InputFactory.Property("moreItems", InputFactory.Dictionary(elementModel))
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, elementModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(useStruct.ToString()));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var elementModelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ElementModel") as ModelProvider;

            var itemsProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Items");
            Assert.IsNotNull(itemsProperty);
            Assert.IsTrue(itemsProperty!.Type.Equals(new CSharpType(typeof(IReadOnlyList<>), elementModelProvider!.Type)));

            var moreItemsProperty = modelProvider.Properties.FirstOrDefault(p => p.Name == "MoreItems");
            Assert.IsNotNull(moreItemsProperty);
            Assert.IsTrue(moreItemsProperty!.Type.Equals(new CSharpType(typeof(IReadOnlyDictionary<,>), typeof(string), elementModelProvider.Type)));
        }

        [Test]
        public async Task BackCompat_ReadOnlyCollectionEnumPropertiesAreRetained()
        {
            var elementEnum = InputFactory.StringEnum(
                "ElementEnum",
                [("value1", "value1"), ("value2", "value2")],
                isExtensible: true);
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("items", InputFactory.Array(elementEnum)),
                    InputFactory.Property("moreItems", InputFactory.Dictionary(elementEnum))
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                inputEnumTypes: [elementEnum],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var elementEnumProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ElementEnum") as EnumProvider;

            var itemsProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Items");
            Assert.IsNotNull(itemsProperty);
            Assert.IsTrue(itemsProperty!.Type.Equals(new CSharpType(typeof(IReadOnlyList<>), elementEnumProvider!.Type)));

            var moreItemsProperty = modelProvider.Properties.FirstOrDefault(p => p.Name == "MoreItems");
            Assert.IsNotNull(moreItemsProperty);
            Assert.IsTrue(moreItemsProperty!.Type.Equals(new CSharpType(typeof(IReadOnlyDictionary<,>), typeof(string), elementEnumProvider.Type)));
        }

        [Test]
        public async Task BackCompat_InternalTypesAreIgnored()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String)),
                    InputFactory.Property("moreItems", InputFactory.Dictionary(InputPrimitiveType.String))
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var itemsProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Items");
            Assert.IsNotNull(itemsProperty);
            Assert.IsTrue(itemsProperty!.Type.Equals(typeof(IList<string>)));

            var moreItemsProperty = modelProvider.Properties.FirstOrDefault(p => p.Name == "MoreItems");
            Assert.IsNotNull(moreItemsProperty);
            Assert.IsTrue(moreItemsProperty!.Type.Equals(typeof(IDictionary<string, string>)));
        }

        [Test]
        public async Task BackCompat_NullableScalarPropertyTypeIsRetained()
        {
            // Regression: when a scalar property was previously generated as nullable
            // but the current spec marks it as non-nullable, the previous nullable type
            // should be preserved to avoid a source-breaking change.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var countProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Count");
            Assert.IsNotNull(countProperty);
            // The current spec says non-nullable int, but the last contract had int? – the
            // generator should preserve the nullable type for backwards compatibility.
            Assert.IsTrue(countProperty!.Type.Equals(new CSharpType(typeof(int), isNullable: true)));
        }

        [Test]
        public async Task BackCompat_NullableReferencePropertiesRetainSpecNullability()
        {
            var bytes = new InputPrimitiveType(InputPrimitiveTypeKind.Bytes, "bytes", "TypeSpec.bytes");
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("unknown", new InputNullableType(InputPrimitiveType.Any), isRequired: true),
                    InputFactory.Property("bytes", new InputNullableType(bytes), isRequired: true),
                    InputFactory.Property("description", new InputNullableType(InputPrimitiveType.String), isRequired: true),
                    InputFactory.Property("items", new InputNullableType(InputFactory.Array(InputPrimitiveType.String)), isRequired: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");
            var properties = modelProvider.Properties.ToDictionary(p => p.Name);

            Assert.IsTrue(properties["Unknown"].Type.IsNullable);
            Assert.IsTrue(properties["Bytes"].Type.IsNullable);
            Assert.IsTrue(properties["Description"].Type.IsNullable);
            Assert.IsTrue(properties["Description"].Type.Equals(typeof(object)));
            Assert.IsTrue(properties["Items"].Type.IsNullable);
            Assert.AreEqual(typeof(IReadOnlyList<>), properties["Items"].Type.FrameworkType);
            Assert.IsFalse(properties["Name"].Type.IsNullable);

            var constructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            var parameters = constructor.Signature.Parameters.ToDictionary(p => p.Name);

            Assert.AreEqual(ParameterValidationType.None, parameters["unknown"].Validation);
            Assert.AreEqual(ParameterValidationType.None, parameters["bytes"].Validation);
            Assert.AreEqual(ParameterValidationType.None, parameters["description"].Validation);
            Assert.AreEqual(ParameterValidationType.None, parameters["items"].Validation);
            Assert.AreEqual(ParameterValidationType.AssertNotNull, parameters["name"].Validation);

            var generatedCode = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.IsFalse(generatedCode.Contains("AssertNotNull(unknown"));
            Assert.IsFalse(generatedCode.Contains("AssertNotNull(bytes"));
            Assert.IsFalse(generatedCode.Contains("AssertNotNull(description"));
            Assert.IsFalse(generatedCode.Contains("AssertNotNull(items"));
            Assert.IsTrue(generatedCode.Contains("AssertNotNull(name"));
            Assert.IsTrue(generatedCode.Contains("Items = items?.ToList();"));
        }

        [Test]
        public async Task BackCompat_ScalarPropertyTypeOverriddenWhenTypeNameDiffers()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var countProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Count");
            Assert.IsNotNull(countProperty);
            // Last contract has `string Count { get; set; }` and the new spec says int – the
            // generator preserves the last contract's type for backwards compatibility.
            Assert.IsTrue(countProperty!.Type.Equals(typeof(string)));
        }

        [Test]
        public async Task BackCompat_EnumPropertyTypeIsRetainedWhenNullabilityDiffers(
            [Values(false, true)] bool isExtensible,
            [Values(false, true)] bool wasFixedEnum)
        {
            // A scalar (non-collection) enum property whose nullability changed between the
            // last contract and the current spec should retain the last contract's nullability.
            var statusEnum = InputFactory.StringEnum(
                "StatusEnum",
                [("Active", "Active"), ("Inactive", "Inactive")],
                isExtensible: isExtensible);
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("status", statusEnum, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                inputEnumTypes: [statusEnum],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(wasFixedEnum ? "Fixed" : null));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);
            modelProvider!.ProcessTypeForBackCompatibility();

            var statusProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Status");
            Assert.IsNotNull(statusProperty);
            Assert.IsTrue(statusProperty!.Type.IsNullable);
            Assert.AreEqual("StatusEnum", statusProperty.Type.Name);
            Assert.IsTrue(statusProperty.Type.IsEnum);
            Assert.AreEqual(isExtensible, statusProperty.Type.IsStruct);
        }

        [Test]
        public async Task BackCompat_PropertyTypeNotChangedWhenLastContractDoesNotContainProperty()
        {
            // Negative test: the last contract has a MockInputModel but with a different property
            // name, so the back-compat lookup for "Count" misses and the spec type is preserved.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var countProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Count");
            Assert.IsNotNull(countProperty);
            // Spec type (non-nullable int) is preserved because the last contract has no matching property.
            Assert.IsTrue(countProperty!.Type.Equals(typeof(int)));
            Assert.IsFalse(countProperty.Type.IsNullable);
        }

        [Test]
        public async Task BackCompat_PropertyTypeNotChangedWhenLastContractDoesNotContainModel()
        {
            // Negative test: the last contract has no MockInputModel at all, so LastContractView
            // is null, the property map is empty, and the spec type is preserved as-is.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);
            // Sanity: there is no last-contract view for this model.
            Assert.IsNull(modelProvider!.LastContractView);

            var countProperty = modelProvider.Properties.FirstOrDefault(p => p.Name == "Count");
            Assert.IsNotNull(countProperty);
            // Spec type (non-nullable int) is preserved because there is no last contract to compare to.
            Assert.IsTrue(countProperty!.Type.Equals(typeof(int)));
            Assert.IsFalse(countProperty.Type.IsNullable);
        }

        [Test]
        public async Task BackCompat_PropertyTypeChangeAllowedWhenPreviousTypeSuppressed()
        {
            // The last contract has `string Count { get; set; }` and the new spec says int. Normally
            // the generator preserves the last contract's `string` type. Here the previous type has
            // been intentionally removed and that removal is accepted in the ApiCompat baseline, so the
            // generator must allow the property to take its current (spec) type instead of preserving
            // a now-removed type.
            var baseline = Helpers.GetApiCompatBaselineFromFile();

            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(method: "BackCompat_ScalarPropertyTypeOverriddenWhenTypeNameDiffers"),
                apiCompatBaseline: baseline);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var countProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Count");
            Assert.IsNotNull(countProperty);
            // The previous `string` type is a baseline-accepted removal, so the current spec type
            // (int) is kept rather than being reverted to `string`.
            Assert.IsTrue(countProperty!.Type.Equals(typeof(int)));
        }

        [Test]
        public async Task BackCompat_PropertyTypeNotPreservedWhenLastContractTypeRemoved()
        {
            // The last contract has `ContentFilterConfiguration ContentFilterConfiguration { get; set; }`, but the
            // ContentFilterConfiguration model has since been renamed and is no longer generated. Preserving the
            // previous type would reference a type that no longer exists, so the current type must be kept.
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
                    InputFactory.Property("contentFilterConfiguration", renamedModel)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, renamedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            using var emitterStream = new MemoryStream();
            using var emitter = new Emitter(emitterStream);
            mockGenerator.Setup(generator => generator.Emitter).Returns(emitter);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ToolboxPolicies") as ModelProvider;
            Assert.IsNotNull(modelProvider);
            var renamedModelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ContentSafetyConfiguration") as ModelProvider;
            Assert.IsNotNull(renamedModelProvider);

            var property = modelProvider!.Properties.Single(p => p.Name == "ContentFilterConfiguration");
            Assert.That(property.Type.AreNamesEqual(renamedModelProvider!.Type), Is.True);
            var fullConstructorParameter = modelProvider.FullConstructor.Signature.Parameters.Single(p => p.Name == "contentFilterConfiguration");
            Assert.That(fullConstructorParameter.Type.AreNamesEqual(renamedModelProvider.Type), Is.True);

            // Re-building the properties must not report the same diagnostic again.
            _ = modelProvider.SpecView.Properties;

            emitterStream.Position = 0;
            using var reader = new StreamReader(emitterStream, Encoding.UTF8, leaveOpen: true);
            var output = await reader.ReadToEndAsync();
            Assert.Multiple(() =>
            {
                Assert.That(output.Split(DiagnosticCodes.UnavailableBackcompatType, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
                Assert.That(output, Does.Contain("\"severity\":\"warning\""));
                Assert.That(output, Does.Contain("ToolboxPolicies.ContentFilterConfiguration"));
                Assert.That(output, Does.Contain("Sample.Models.ContentFilterConfiguration"));
            });
        }

        [Test]
        public async Task BackCompat_CollectionPropertyTypeNotPreservedWhenLastContractElementTypeRemoved()
        {
            // The last contract has `IReadOnlyList<ContentFilterConfiguration>` and
            // `IReadOnlyDictionary<string, ContentFilterConfiguration>` properties, but the element type
            // has since been renamed and is no longer generated, so the current types must be kept.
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
                    InputFactory.Property("items", InputFactory.Array(renamedModel)),
                    InputFactory.Property("moreItems", InputFactory.Dictionary(renamedModel))
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, renamedModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ToolboxPolicies") as ModelProvider;
            Assert.IsNotNull(modelProvider);
            var renamedModelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ContentSafetyConfiguration") as ModelProvider;
            Assert.IsNotNull(renamedModelProvider);

            var itemsProperty = modelProvider!.Properties.Single(p => p.Name == "Items");
            Assert.That(itemsProperty.Type.AreNamesEqual(new CSharpType(typeof(IList<>), renamedModelProvider!.Type)), Is.True);

            var moreItemsProperty = modelProvider.Properties.Single(p => p.Name == "MoreItems");
            Assert.That(moreItemsProperty.Type.AreNamesEqual(new CSharpType(typeof(IDictionary<,>), typeof(string), renamedModelProvider.Type)), Is.True);
        }

        [Test]
        public async Task BackCompat_ArrayPropertyTypesCheckNestedElementAvailability()
        {
            var available = InputFactory.Model("Available");
            var renamed = InputFactory.Model("Renamed");
            var inputModel = InputFactory.Model(
                "ToolboxPolicies",
                properties:
                [
                    InputFactory.Property("availableItems", InputFactory.Array(available)),
                    InputFactory.Property("removedItems", InputFactory.Array(renamed))
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, available, renamed],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var model = (ModelProvider)CodeModelGenerator.Instance.OutputLibrary.TypeProviders.Single(t => t.Name == "ToolboxPolicies");
            var availableType = CodeModelGenerator.Instance.TypeFactory.CreateModel(available)!.Type;
            var renamedType = CodeModelGenerator.Instance.TypeFactory.CreateModel(renamed)!.Type;
            var availableProperty = model.Properties.Single(p => p.Name == "AvailableItems");
            var removedProperty = model.Properties.Single(p => p.Name == "RemovedItems");

            Assert.Multiple(() =>
            {
                Assert.That(availableProperty.Type.IsArray, Is.True);
                Assert.That(availableProperty.Type.ElementType.AreNamesEqual(new CSharpType(typeof(List<>), availableType)), Is.True);
                Assert.That(removedProperty.Type.AreNamesEqual(new CSharpType(typeof(IList<>), renamedType)), Is.True);
            });
        }

        [Test]
        public async Task BackCompat_ArrayPropertyTypeChangeAllowedWhenElementSuppressed()
        {
            var renamed = InputFactory.Model("Renamed");
            var inputModel = InputFactory.Model(
                "ToolboxPolicies",
                properties:
                [
                    InputFactory.Property("direct", InputFactory.Array(renamed)),
                    InputFactory.Property("nested", InputFactory.Array(renamed)),
                    InputFactory.Property("unsuppressed", InputFactory.Array(renamed))
                ]);
            var baseline = Helpers.GetApiCompatBaselineFromFile();
            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, renamed],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                apiCompatBaseline: baseline);
            using var emitterStream = new MemoryStream();
            using var emitter = new Emitter(emitterStream);
            mockGenerator.Setup(generator => generator.Emitter).Returns(emitter);

            var model = (ModelProvider)CodeModelGenerator.Instance.OutputLibrary.TypeProviders.Single(t => t.Name == "ToolboxPolicies");
            var renamedType = CodeModelGenerator.Instance.TypeFactory.CreateModel(renamed)!.Type;
            foreach (var name in new[] { "Direct", "Nested", "Unsuppressed" })
            {
                Assert.That(model.Properties.Single(p => p.Name == name).Type.AreNamesEqual(new CSharpType(typeof(IList<>), renamedType)), Is.True);
            }

            emitter.WriteBufferedMessages();
            emitterStream.Position = 0;
            using var reader = new StreamReader(emitterStream, Encoding.UTF8, leaveOpen: true);
            var output = await reader.ReadToEndAsync();
            Assert.Multiple(() =>
            {
                Assert.That(output, Does.Contain("ToolboxPolicies.Direct"));
                Assert.That(output, Does.Contain("ToolboxPolicies.Nested"));
                Assert.That(output, Does.Contain("accepted removal in the ApiCompat baseline"));
                Assert.That(output, Does.Contain("\"level\":\"info\""));
                Assert.That(output.Split(DiagnosticCodes.UnavailableBackcompatType, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
                Assert.That(output, Does.Contain("ToolboxPolicies.Unsuppressed"));
            });
        }

        [Test]
        public async Task BackCompat_PropertyTypePreservedWhenLastContractTypeStillGenerated()
        {
            // The previous property type is still generated from the spec, so it is preserved even when
            // the property is built before the model of the previous type has been created.
            var previousModel = InputFactory.Model(
                "ContentFilterConfiguration",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ]);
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
                    InputFactory.Property("contentFilterConfiguration", renamedModel)
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, renamedModel, previousModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(method: "BackCompat_PropertyTypeNotPreservedWhenLastContractTypeRemoved"));
            using var emitterStream = new MemoryStream();
            using var emitter = new Emitter(emitterStream);
            mockGenerator.Setup(generator => generator.Emitter).Returns(emitter);

            var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);
            Assert.IsNotNull(modelProvider);

            var property = modelProvider!.Properties.Single(p => p.Name == "ContentFilterConfiguration");
            var previousModelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(previousModel);
            Assert.IsNotNull(previousModelProvider);
            Assert.That(property.Type.AreNamesEqual(previousModelProvider!.Type), Is.True);

            emitterStream.Position = 0;
            using var reader = new StreamReader(emitterStream, Encoding.UTF8, leaveOpen: true);
            var output = await reader.ReadToEndAsync();
            Assert.That(output, Does.Not.Contain(DiagnosticCodes.UnavailableBackcompatType));
        }

        [Test]
        public async Task BackCompat_PropertyTypePreservedWhenLastContractTypeDefinedInCustomCode()
        {
            // The previous property type is no longer generated from the spec, but custom code still
            // defines it, so it is preserved.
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
                    InputFactory.Property("contentFilterConfiguration", renamedModel)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel, renamedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(method: "BackCompat_PropertyTypeNotPreservedWhenLastContractTypeRemoved"));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ToolboxPolicies") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var property = modelProvider!.Properties.Single(p => p.Name == "ContentFilterConfiguration");
            Assert.AreEqual("ContentFilterConfiguration", property.Type.Name);
            Assert.AreEqual("Sample.Models", property.Type.Namespace);
        }

        [Test]
        public async Task BackCompat_PropertyTypePreservedWhenLastContractTypeIsGenericReferencedAssemblyType()
        {
            // The last contract has `IList<DataFactoryElement<string>> Operators`, where DataFactoryElement<T> is a
            // generic type defined in a referenced assembly. The type is still available, so it must be preserved
            // rather than reported as unavailable even though the current spec type is `IList<string>`.
            var testDirectory = Helpers.GetAssetFileOrDirectoryPath(false);
            string externalSource = File.ReadAllText(Path.Combine(testDirectory, "External", "DataFactoryElement.cs"));
            var external = CSharpCompilation.Create(
                "External.Elements",
                [CSharpSyntaxTree.ParseText(externalSource)],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var dll = new MemoryStream();
            var emitted = external.Emit(dll);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

            var inputModel = InputFactory.Model(
                "ToolboxPolicies",
                properties:
                [
                    InputFactory.Property("operators", InputFactory.Array(InputPrimitiveType.String))
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                additionalMetadataReferences: [MetadataReference.CreateFromImage(dll.ToArray())],
                compilation: async () => await Helpers.GetCompilationFromSourceFilesAsync([]),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoriesAsync(
                    [Path.Combine(testDirectory, "LastContract")],
                    Path.Combine(testDirectory, "Generated")));
            using var emitterStream = new MemoryStream();
            using var emitter = new Emitter(emitterStream);
            mockGenerator.Setup(generator => generator.Emitter).Returns(emitter);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "ToolboxPolicies") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var property = modelProvider!.Properties.Single(p => p.Name == "Operators");
            Assert.Multiple(() =>
            {
                Assert.That(property.Type.IsList, Is.True);
                Assert.That(property.Type.ElementType.Name, Is.EqualTo("DataFactoryElement"));
                Assert.That(property.Type.ElementType.Namespace, Is.EqualTo("External.Elements"));
                Assert.That(property.Type.ElementType.Arguments.Single().Equals(typeof(string)), Is.True);
                Assert.That(property.Type.ElementType.IsEnum, Is.False);
            });

            emitter.WriteBufferedMessages();
            emitterStream.Position = 0;
            using var reader = new StreamReader(emitterStream, Encoding.UTF8, leaveOpen: true);
            Assert.That(await reader.ReadToEndAsync(), Does.Not.Contain(DiagnosticCodes.UnavailableBackcompatType));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task BackCompat_PropertyTypePreservedWhenLastContractTypeIsInProgress(bool derivedFirst)
        {
            // The last contract has `Derived : Parent` and `Parent.Value : Derived`. Restoring Derived's base
            // builds Parent's properties while Derived's Type is still being built, so Derived must not be
            // reported as unavailable regardless of the model creation order.
            var derived = InputFactory.Model("Derived", properties: []);
            var parent = InputFactory.Model("Parent", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: derivedFirst ? [derived, parent] : [parent, derived],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            using var emitterStream = new MemoryStream();
            using var emitter = new Emitter(emitterStream);
            mockGenerator.Setup(generator => generator.Emitter).Returns(emitter);

            var models = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().ToArray();
            var derivedProvider = models.Single(model => model.Name == "Derived");
            var parentProvider = models.Single(model => model.Name == "Parent");

            Assert.Multiple(() =>
            {
                Assert.That(derivedProvider.BaseType?.Name, Is.EqualTo("Parent"));
                Assert.That(parentProvider.Properties.Single(p => p.Name == "Value").Type.AreNamesEqual(derivedProvider.Type), Is.True);
            });

            emitter.WriteBufferedMessages();
            emitterStream.Position = 0;
            using var reader = new StreamReader(emitterStream, Encoding.UTF8, leaveOpen: true);
            Assert.That(await reader.ReadToEndAsync(), Does.Not.Contain(DiagnosticCodes.UnavailableBackcompatType));
        }

        [Test]
        public async Task BackCompat_InternalPropertyInLastContractIsIgnored()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                properties:
                [
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var countProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Count");
            Assert.IsNotNull(countProperty);
            Assert.IsTrue(countProperty!.Type.Equals(typeof(int)));
        }

        [Test]
        public async Task BackCompat_NonAbstractTypeIsRespected()
        {
            var discriminatorEnum = InputFactory.StringEnum("kindEnum", [("One", "one"), ("Two", "two")]);
            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputFactory.EnumMember.String("One", "one", discriminatorEnum), isRequired: true, isDiscriminator: true),
                    InputFactory.Property("derivedProp", InputPrimitiveType.Int32, isRequired: true)
                ]);
            var inputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", discriminatorEnum, isRequired: false, isDiscriminator: true),
                    InputFactory.Property("baseProp", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "BaseModel") as ModelProvider;

            Assert.IsNotNull(modelProvider);
            Assert.IsFalse(modelProvider!.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract));
            Assert.IsTrue(modelProvider.Constructors.Any(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)));
        }

        [Test]
        public async Task BackCompat_NonAbstractTypeIsRespected_NamespaceChangedInVisitor()
        {
            var discriminatorEnum = InputFactory.StringEnum("kindEnum", [("One", "one"), ("Two", "two")]);
            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputFactory.EnumMember.String("One", "one", discriminatorEnum), isRequired: true, isDiscriminator: true),
                    InputFactory.Property("derivedProp", InputPrimitiveType.Int32, isRequired: true)
                ]);
            var inputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", discriminatorEnum, isRequired: false, isDiscriminator: true),
                    InputFactory.Property("baseProp", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "BaseModel") as ModelProvider;
            // simulate a visitor that changes the model's namespace
            modelProvider!.Update(@namespace: "Sample.Models.NewNamespace");
            Assert.IsNotNull(modelProvider);
            Assert.IsFalse(modelProvider!.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract));
            Assert.IsTrue(modelProvider.Constructors.Any(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)));
        }

        [Test]
        public async Task BackCompat_NonAbstractTypeIsRespected_NameChangedInVisitor()
        {
            var discriminatorEnum = InputFactory.StringEnum("kindEnum", [("One", "one"), ("Two", "two")]);
            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputFactory.EnumMember.String("One", "one", discriminatorEnum), isRequired: true, isDiscriminator: true),
                    InputFactory.Property("derivedProp", InputPrimitiveType.Int32, isRequired: true)
                ]);
            var inputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", discriminatorEnum, isRequired: false, isDiscriminator: true),
                    InputFactory.Property("baseProp", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "BaseModel") as ModelProvider;
            // simulate a visitor that changes the model's name
            modelProvider!.Update(name: "NewBaseModel");
            Assert.IsNotNull(modelProvider);
            Assert.IsFalse(modelProvider!.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract));
            Assert.IsTrue(modelProvider.Constructors.Any(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)));
        }

        [Test]
        public void PublicModelsAreIncludedInAdditionalRootTypes()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                access: "public");

            MockHelpers.LoadMockGenerator(
                inputModelTypes: [inputModel]);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var rootTypes = CodeModelGenerator.Instance.AdditionalRootTypes;
            Assert.IsTrue(rootTypes.Contains("Sample.Models.MockInputModel"));

            using var session = ProviderReferenceMapAnalyzer.PrepareForGeneration(
                CodeModelGenerator.Instance.OutputLibrary.TypeProviders.ToList());
            Assert.IsTrue(modelProvider!.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Public));
            Assert.IsTrue(ProviderReferenceMapAnalyzer.ShouldWriteProvider(modelProvider));
        }

        [Test]
        public void InternalModelsAreNotIncludedInAdditionalRootTypes()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                access: "internal");

            MockHelpers.LoadMockGenerator(
                inputModelTypes: [inputModel]);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var rootTypes = CodeModelGenerator.Instance.AdditionalRootTypes;
            Assert.IsFalse(rootTypes.Contains("Sample.Models.MockInputModel"));
        }

        [Test]
        public void KeepSetsReflectTypeProvidersAddedAfterFirstAccess()
        {
            var inputModel = InputFactory.Model("MockInputModel", access: "public");
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel]);
            var provider = new DerivedModelProviderReadingOwnField(inputModel);

            _ = CodeModelGenerator.Instance.AdditionalRootTypes;
            _ = CodeModelGenerator.Instance.NonRootTypes;

            CodeModelGenerator.Instance.AddTypeToKeep(provider);
            CodeModelGenerator.Instance.AddTypeToKeep(provider, isRoot: false);

            var fullyQualifiedName = provider.Type.FullyQualifiedName;
            Assert.IsTrue(CodeModelGenerator.Instance.AdditionalRootTypes.Contains(fullyQualifiedName));
            Assert.IsTrue(CodeModelGenerator.Instance.NonRootTypes.Contains(fullyQualifiedName));
        }

        // Regression test for two complementary fixes:
        //
        // 1. ModelProvider no longer registers itself with AddTypeToKeep from its constructor,
        //    so construction does not dispatch a virtual call chain
        //    (AddTypeToKeep -> TypeProvider.Type -> BaseType -> virtual BuildBaseType()) on a
        //    partially-constructed derived ModelProvider whose override reads derived-class fields
        //    that are still uninitialized.
        //
        // 2. AddTypeToKeep(TypeProvider) defers FQN resolution until the keep set is consumed,
        //    so even ctor-time callers cannot force premature TypeProvider.Type evaluation.
        [Test]
        public void DerivedModelProviderConstructionDoesNotForceTypeEvaluation()
        {
            var inputModel = InputFactory.Model("MockInputModel", access: "public");
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel]);

            // (1) Constructing a derived ModelProvider whose BuildBaseType reads a derived field
            //     must not throw.
            DerivedModelProviderReadingOwnField? provider = null;
            Assert.DoesNotThrow(() => provider = new DerivedModelProviderReadingOwnField(inputModel));

            // (2) AddTypeToKeep(TypeProvider) must not throw and the provider's FQN must appear
            //     once the keep set is materialized.
            Assert.DoesNotThrow(() => CodeModelGenerator.Instance.AddTypeToKeep(provider!));
            var rootTypes = CodeModelGenerator.Instance.AdditionalRootTypes;
            Assert.IsTrue(rootTypes.Contains(provider!.Type.FullyQualifiedName));
        }

        private sealed class DerivedModelProviderReadingOwnField : ModelProvider
        {
            private readonly InputModelType _derivedInputModel;

            public DerivedModelProviderReadingOwnField(InputModelType inputModel) : base(inputModel)
            {
                _derivedInputModel = inputModel;
            }

            protected override CSharpType? BuildBaseType()
            {
                // Reading a derived-class field that base(...) cannot have populated yet.
                // If the framework forces Type evaluation during base ctor, this NREs.
                _ = _derivedInputModel.DiscriminatorValue;
                return base.BuildBaseType();
            }
        }

        [Test]
        public void DerivedModelProviderConstructionDoesNotForceNameEvaluation()
        {
            var inputModel = InputFactory.Model("MockInputModel", access: "public");
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel]);

            TestModelProvider? provider = null;
            Assert.DoesNotThrow(() => provider = new TestModelProvider(inputModel, "ProjectedModel"));
            Assert.AreEqual("ProjectedModel", provider!.Name);
        }

        // Regression for the second virtual-call-in-ctor offender: ModelProvider..ctor used to
        // eagerly compute DiscriminatorValueExpression, which read BaseModelProvider and thus
        // virtually dispatched BuildBaseType()/BuildBaseModel() onto a partially-constructed
        // derived class. Surfaced while validating the Cdn provisioning migration (the keep-set
        // fix alone was not sufficient when the model has a base + discriminator value).
        [Test]
        public void DerivedModelProviderConstructionDoesNotForceDiscriminatorEvaluation()
        {
            var discriminatorEnum = InputFactory.StringEnum("kindEnum", [("One", "one"), ("Two", "two")]);
            var baseInputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", discriminatorEnum, isRequired: false, isDiscriminator: true),
                ]);
            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                baseModel: baseInputModel,
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputFactory.EnumMember.String("One", "one", discriminatorEnum), isRequired: true, isDiscriminator: true),
                ]);
            MockHelpers.LoadMockGenerator(inputModelTypes: [baseInputModel, derivedInputModel]);

            // Constructing a derived ModelProvider whose BuildBaseType reads a derived field
            // must not throw, even when the input model has a base + discriminator value.
            DerivedModelProviderReadingOwnField? provider = null;
            Assert.DoesNotThrow(() => provider = new DerivedModelProviderReadingOwnField(derivedInputModel));

            // The discriminator expression must still be available once consumed lazily
            // (callers under emission/serialization rely on it).
            Assert.DoesNotThrow(() => { _ = provider!.DiscriminatorValueExpression; });
        }

        [TestCase(true, true, InputModelTypeUsage.Output, true, false)]
        [TestCase(true, false, InputModelTypeUsage.Output, true, false)]
        [TestCase(false, true, InputModelTypeUsage.Output, true, false)]
        [TestCase(false, false, InputModelTypeUsage.Output, true, false)]
        [TestCase(true, true, InputModelTypeUsage.Input, true, false)]
        [TestCase(true, true, InputModelTypeUsage.Input | InputModelTypeUsage.Output, true, true)]
        [TestCase(true, false, InputModelTypeUsage.Input, false, false)]
        [TestCase(false, true, InputModelTypeUsage.Input, true, true)]
        [TestCase(false, false, InputModelTypeUsage.Input, true, true)]
        public void ConstantPropertiesAccessibility(
            bool isRequired,
            bool isNullable,
            InputModelTypeUsage usage,
            bool shouldBePublic,
            bool shouldHaveSetter)
        {
            var inputType = InputFactory.Literal.String("constant", "prop1");
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: usage,
                properties:
                [
                    InputFactory.Property("prop1", isNullable? new InputNullableType(inputType) : inputType, isRequired: isRequired),
                ]);

            MockHelpers.LoadMockGenerator(
                inputModelTypes: [inputModel]);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var prop = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Prop1");
            Assert.IsNotNull(prop);
            Assert.AreEqual(shouldBePublic, prop!.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.AreEqual(shouldHaveSetter, prop.Body.HasSetter);
        }

        [Test]
        public void ExternalTypeModelUsedAsProperty()
        {
            // Test a model decorated with alternateType that references System.Uri
            var externalType = InputFactory.Union(
                [InputPrimitiveType.String],
                "ExternalUnion",
                new InputExternalTypeMetadata("System.Uri", null, null));
            var modelWithExternal = InputFactory.Model("ExternalModel");

            // Create a model that uses the external type as a property
            var containerModel = InputFactory.Model(
                "ContainerModel",
                properties:
                [
                    InputFactory.Property("externalProp", externalType),
                    InputFactory.Property("normalProp", InputPrimitiveType.String)
                ]);

            MockHelpers.LoadMockGenerator(
                inputModelTypes: [modelWithExternal, containerModel]);

            var containerProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .SingleOrDefault(t => t.Name == "ContainerModel") as ModelProvider;
            Assert.IsNotNull(containerProvider);

            // The property with external type should be resolved to System.Uri
            var externalProp = containerProvider!.Properties.FirstOrDefault(p => p.Name == "ExternalProp");
            Assert.IsNotNull(externalProp);
            Assert.AreEqual(typeof(Uri), externalProp!.Type.FrameworkType);

            // Normal property should still work
            var normalProp = containerProvider.Properties.FirstOrDefault(p => p.Name == "NormalProp");
            Assert.IsNotNull(normalProp);
            Assert.AreEqual(typeof(string), normalProp!.Type.FrameworkType);
        }

        [Test]
        public void ExternalTypePropertyIsResolved()
        {
            // Test a property decorated with alternateType
            var externalType = InputFactory.Union(
                [InputPrimitiveType.String],
                "ExternalUnion",
                new InputExternalTypeMetadata("System.Net.IPAddress", "System.Net.Primitives", "4.3.0"));

            var model = InputFactory.Model(
                "ModelWithExternalProperty",
                properties:
                [
                    InputFactory.Property("ipAddress", externalType),
                    InputFactory.Property("name", InputPrimitiveType.String)
                ]);

            MockHelpers.LoadMockGenerator(
                inputModelTypes: [model]);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .SingleOrDefault(t => t.Name == "ModelWithExternalProperty") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            // The property with external type should be resolved
            var ipAddressProp = modelProvider!.Properties.FirstOrDefault(p => p.Name == "IPAddress");
            Assert.IsNotNull(ipAddressProp);
            Assert.IsNotNull(ipAddressProp!.Type.FrameworkType);

            // Verify it's the correct framework type
            var normalProp = modelProvider.Properties.FirstOrDefault(p => p.Name == "Name");
            Assert.IsNotNull(normalProp);
            Assert.AreEqual(typeof(string), normalProp!.Type.FrameworkType);
        }

        [Test]
        public void UnsupportedExternalTypeEmitsDiagnostic()
        {
            // External type whose Identity is not a known framework type AND whose Package is null:
            // resolution fails immediately and the property is skipped.
            var externalType = InputFactory.Union(
                [InputPrimitiveType.String],
                "ExternalUnion",
                new InputExternalTypeMetadata("Azure.Core.Expressions.DataFactoryExpression", null, null));

            var model = InputFactory.Model(
                "ModelWithUnsupportedExternal",
                properties:
                [
                    InputFactory.Property("expression", externalType),
                    InputFactory.Property("value", InputPrimitiveType.String)
                ]);

            MockHelpers.LoadMockGenerator(
                inputModelTypes: [model]);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .SingleOrDefault(t => t.Name == "ModelWithUnsupportedExternal") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            // The unsupported external type property should be skipped (null type results in skipped property)
            // Only the normal property should remain
            var props = modelProvider!.Properties;

            // The value property should exist
            var valueProp = props.FirstOrDefault(p => p.Name == "Value");
            Assert.IsNotNull(valueProp);

            // The unresolvable external property should have been dropped.
            Assert.IsNull(props.FirstOrDefault(p => p.Name == "Expression"));
        }

        [Test, NonParallelizable]
        public async Task ExternalTypePropertyResolvedFromNuGetCache()
        {
            // External type whose Identity is not a framework type but whose Package can be located in the
            // NuGet cache: the dynamic-loading fallback resolves the type and the property is emitted.
            // Marked NonParallelizable because the test mutates the process-wide NUGET_PACKAGES env var
            // and the static external-type resolver state.
            var tempDir = Path.Combine(Path.GetTempPath(), "TestArtifacts", Guid.NewGuid().ToString());
            var nugetCacheDir = Path.Combine(tempDir, "NuGetCache");
            Directory.CreateDirectory(nugetCacheDir);

            const string pkgName = "Test.ModelProvider.External";
            const string pkgVersion = "1.0.0";
            const string typeName = "Test.ModelProvider.External.MyExternalType";
            FakeNuGetPackage.Create(
                nugetCacheDir,
                pkgName,
                pkgVersion,
                $"namespace {pkgName} {{ public class MyExternalType {{ }} }}");

            var originalNugetPackages = Environment.GetEnvironmentVariable("NUGET_PACKAGES", EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable("NUGET_PACKAGES", nugetCacheDir, EnvironmentVariableTarget.Process);

            ExternalTypeReferenceResolver.Reset();
            try
            {
                var external = new InputExternalTypeMetadata(typeName, pkgName, null);
                var externalUnion = InputFactory.Union([InputPrimitiveType.String], "ExternalUnion", external);
                var model = InputFactory.Model(
                    "ModelWithResolvableExternal",
                    properties:
                    [
                        InputFactory.Property("dynamic", externalUnion),
                        InputFactory.Property("name", InputPrimitiveType.String)
                    ]);

                await CreateProjectAndLoadDependencies([pkgName], [pkgVersion], tempDir, nugetCacheDir, model);
                await ExternalTypeReferenceResolver.ResolveAllAsync();

                var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                    .SingleOrDefault(t => t.Name == "ModelWithResolvableExternal") as ModelProvider;
                Assert.IsNotNull(modelProvider);

                var dynamicProp = modelProvider!.Properties.FirstOrDefault(p => p.Name == "Dynamic");
                Assert.IsNotNull(dynamicProp, "Dynamically-resolved external property should be emitted, not skipped.");
                Assert.IsNotNull(dynamicProp!.Type.FrameworkType);
                Assert.AreEqual(typeName, dynamicProp.Type.FrameworkType.FullName);

                var nameProp = modelProvider.Properties.FirstOrDefault(p => p.Name == "Name");
                Assert.IsNotNull(nameProp);
            }
            finally
            {
                ExternalTypeReferenceResolver.Reset();
                Environment.SetEnvironmentVariable("NUGET_PACKAGES", originalNugetPackages, EnvironmentVariableTarget.Process);
                Directory.Delete(tempDir, true);
            }
        }

        private async Task CreateProjectAndLoadDependencies(string[] packages, string?[] versions, string temporaryDir, string nugetCache, InputModelType model)
        {
            _projectDir = Path.Combine(temporaryDir, "ProjectDir");
            Directory.CreateDirectory(Path.Combine(_projectDir, "src"));
            Assert.That(packages.Length, Is.EqualTo(versions.Length), "Each package must have a version (it can be null)");
            StringBuilder sbPackagesProject = new();
            StringBuilder sbPackagesAssets = new();
            string tab = "    ";
            for (int i = 0; i < packages.Length; i++)
            {
                sbPackagesProject.Append($"\n  <PackageReference Include=\"{packages[i]}\">\n    <Version>{versions[i]}</Version>\n  </PackageReference>\n");
                sbPackagesAssets.Append($"\n{tab}{tab}\"{packages[i]}\": {{\n{tab}{tab}{tab}\"type\": \"package\",\n{tab}{tab}{tab}\"dependencies\": {{}}\n{tab}{tab}}}\n");
            }
            var csprojContent = $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <TargetFrameworks>netstandard2.0;net10.0</TargetFrameworks>
  </PropertyGroup>
  <ItemGroup>{sbPackagesProject}</ItemGroup>
</Project>";
            string minimalProjectAssets = $$"""
            {
              "version": 4,
              "targets": {
                  "netstandard2.0": {{{sbPackagesAssets}}
                  },
                  "net10.0": {{{sbPackagesAssets}}
                  }
              }
            }
            """;
            Assert.That(_projectDir, Is.Not.Null.And.Not.Empty);
            Directory.CreateDirectory(Path.Combine(_projectDir!, "src"));
            Directory.CreateDirectory(Path.Combine(_projectDir!, "src", "obj"));
            string ns = "TestProject";
            File.WriteAllText(Path.Combine(_projectDir!, "src", "obj", "project.assets.json"), minimalProjectAssets);
            File.WriteAllText(Path.Combine(_projectDir!, "src", $"{ns}.csproj"), csprojContent);

            MockHelpers.LoadMockGenerator(
                inputNamespaceName: ns,
                outputPath: _projectDir!,
                inputModelTypes: [model],
                configuration: $"{{\"package-name\": \"{ns}\"}}");
            await GeneratedCodeWorkspace.AddPackageReferencesFromProject();
            var nugetConfigPath = Path.Combine(_projectDir, "NuGet.Config");
            var normalizedCachePath = nugetCache.Replace("\\", "/");
            var config = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
    <packageSources>
        <clear />
        <add key=""local-cache"" value=""{normalizedCachePath}"" />
    </packageSources>
    <disabledPackageSources>
        <clear />
    </disabledPackageSources>
</configuration>";
            await File.WriteAllTextAsync(nugetConfigPath, config);
        }

        [Test]
        public void ModelWithOptionalDiscriminatorProperty()
        {
            var discriminatorEnum = InputFactory.StringEnum("kindEnum", [("One", "one"), ("Two", "two")]);
            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputFactory.EnumMember.String("One", "one", discriminatorEnum), isRequired: true, isDiscriminator: true),
                    InputFactory.Property("derivedProp", InputPrimitiveType.Int32, isRequired: true)
                ]);
            var inputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", discriminatorEnum, isRequired: false, isDiscriminator: true),
                    InputFactory.Property("baseProp", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            MockHelpers.LoadMockGenerator(
                inputModelTypes: [inputModel, derivedInputModel],
                inputEnumTypes: [discriminatorEnum]);

            var modelProvider =
                CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "DerivedModel")
                    as ModelProvider;
            Assert.IsNotNull(modelProvider);

            var writer = new TypeProviderWriter(modelProvider!);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultiLayerDiscriminator_IntermediateWithoutDiscriminator()
        {
            // Test hierarchy: Pet (base, no discriminator) → Cat (intermediate, no discriminator) → Tiger (leaf, discriminator: "tiger")

            InputModelType tigerModel = InputFactory.Model(
                "tiger",
                discriminatedKind: "tiger",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("stripes", InputPrimitiveType.Int32, isRequired: true)
                ]);

            InputModelType catModel = InputFactory.Model(
                "cat",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "tiger", tigerModel } });

            var baseModel = InputFactory.Model(
                "pet",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel } });

            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, catModel, tigerModel]);

            var tigerProvider = new ModelProvider(tigerModel);

            Assert.AreEqual(2, tigerProvider.Constructors.Count);

            var publicConstructor = tigerProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(publicConstructor);
            Assert.AreEqual(MethodSignatureModifiers.Public, publicConstructor!.Signature.Modifiers);

            // Tiger's public constructor should have parameters: name (from Pet), meows (from Cat), stripes (from Tiger)
            var publicParams = publicConstructor.Signature.Parameters;
            Assert.AreEqual(3, publicParams.Count);
            Assert.AreEqual("name", publicParams[0].Name);
            Assert.AreEqual(typeof(string), publicParams[0].Type.FrameworkType);
            Assert.AreEqual("meows", publicParams[1].Name);
            Assert.AreEqual(typeof(bool), publicParams[1].Type.FrameworkType);
            Assert.AreEqual("stripes", publicParams[2].Name);
            Assert.AreEqual(typeof(int), publicParams[2].Type.FrameworkType);

            // Tiger should call base constructor with only base parameters (no discriminator from Cat since Cat doesn't have one)
            var initializer = publicConstructor.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsTrue(initializer!.IsBase);

            // Should have name and meows parameters from base chain (no discriminator since Cat has no discriminatedKind)
            Assert.AreEqual(2, initializer.Arguments.Count);
            Assert.AreEqual("name", initializer.Arguments[0].ToDisplayString());
            Assert.AreEqual("meows", initializer.Arguments[1].ToDisplayString());

            // Verify internal (serialization) constructor signature and parameters
            var internalConstructor = tigerProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(internalConstructor);
            Assert.AreEqual(MethodSignatureModifiers.Internal, internalConstructor!.Signature.Modifiers);

            // Internal constructor should have all parameters including serialization params
            var internalParams = internalConstructor.Signature.Parameters;
            Assert.IsTrue(internalParams.Count >= 4);

            var internalInitializer = internalConstructor.Signature.Initializer;
            Assert.IsNotNull(internalInitializer);
            Assert.IsTrue(internalInitializer!.IsBase);
        }

        [Test]
        public void TestMultiLayerDiscriminator_IntermediateWithDiscriminator()
        {
            // Test hierarchy: Pet (base, no discriminator) → Cat (intermediate, discriminator: "cat") → DomesticCat (leaf, discriminator: "domestic")

            InputModelType domesticCatModel = InputFactory.Model(
                "domesticCat",
                discriminatedKind: "domestic",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("breed", InputPrimitiveType.String, isRequired: true)
                ]);

            InputModelType catModel = InputFactory.Model(
                "cat",
                discriminatedKind: "cat",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "domestic", domesticCatModel } });

            var baseModel = InputFactory.Model(
                "pet",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel } });

            MockHelpers.LoadMockGenerator(inputModelTypes: [baseModel, catModel, domesticCatModel]);

            var domesticCatProvider = new ModelProvider(domesticCatModel);
            var catProvider = new ModelProvider(catModel);

            Assert.AreEqual(2, domesticCatProvider.Constructors.Count);

            var publicConstructor = domesticCatProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(publicConstructor);
            Assert.AreEqual(MethodSignatureModifiers.Public, publicConstructor!.Signature.Modifiers);

            // DomesticCat's public constructor should have parameters: name (from Pet), meows (from Cat), breed (from DomesticCat)
            var publicParams = publicConstructor.Signature.Parameters;
            Assert.AreEqual(3, publicParams.Count);
            Assert.AreEqual("name", publicParams[0].Name);
            Assert.AreEqual(typeof(string), publicParams[0].Type.FrameworkType);
            Assert.AreEqual("meows", publicParams[1].Name);
            Assert.AreEqual(typeof(bool), publicParams[1].Type.FrameworkType);
            Assert.AreEqual("breed", publicParams[2].Name);
            Assert.AreEqual(typeof(string), publicParams[2].Type.FrameworkType);

            // DomesticCat should call Cat's dual constructor with discriminator value since Cat has discriminatedKind
            var initializer = publicConstructor.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsTrue(initializer!.IsBase);

            // Should have discriminator + parameters from Cat's dual constructor pattern
            Assert.AreEqual(3, initializer.Arguments.Count); // discriminator "domestic" + name + meows
            Assert.AreEqual("\"domestic\"", initializer.Arguments[0].ToDisplayString());
            Assert.AreEqual("name", initializer.Arguments[1].ToDisplayString());
            Assert.AreEqual("meows", initializer.Arguments[2].ToDisplayString());

            // Verify Cat also has dual constructor pattern (public and protected)
            Assert.AreEqual(3, catProvider.Constructors.Count);

            var internalConstructor = domesticCatProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(internalConstructor);
            Assert.AreEqual(MethodSignatureModifiers.Internal, internalConstructor!.Signature.Modifiers);

            var internalInitializer = internalConstructor.Signature.Initializer;
            Assert.IsNotNull(internalInitializer);
            Assert.IsTrue(internalInitializer!.IsBase);
        }

        [Test]
        public void TestMultiLayerDiscriminator_ThreeLayers()
        {
            // Test hierarchy: Animal (base) → Pet (discriminator: "pet") → Cat (discriminator: "cat") → DomesticCat (discriminator: "domestic")

            InputModelType domesticCatModel = InputFactory.Model(
                "domesticCat",
                discriminatedKind: "domestic",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("breed", InputPrimitiveType.String, isRequired: true)
                ]);

            InputModelType catModel = InputFactory.Model(
                "cat",
                discriminatedKind: "cat",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "domestic", domesticCatModel } });

            InputModelType petModel = InputFactory.Model(
                "pet",
                discriminatedKind: "pet",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel } });

            var animalModel = InputFactory.Model(
                "animal",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("species", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "pet", petModel } });

            MockHelpers.LoadMockGenerator(inputModelTypes: [animalModel, petModel, catModel, domesticCatModel]);

            var domesticCatProvider = new ModelProvider(domesticCatModel);
            var catProvider = new ModelProvider(catModel);
            var petProvider = new ModelProvider(petModel);
            var animalProvider = new ModelProvider(animalModel);

            Assert.IsNotNull(domesticCatProvider.BaseModelProvider);
            Assert.IsNotNull(domesticCatProvider.BaseModelProvider!.BaseModelProvider);
            Assert.IsNotNull(domesticCatProvider.BaseModelProvider!.BaseModelProvider!.BaseModelProvider);

            Assert.AreEqual(2, domesticCatProvider.Constructors.Count); // public, internal (leaf type)
            Assert.AreEqual(3, catProvider.Constructors.Count); // public, protected with discriminator, internal
            Assert.AreEqual(3, petProvider.Constructors.Count); // public, protected with discriminator, internal
            Assert.AreEqual(2, animalProvider.Constructors.Count); // public, internal (base type)

            // Verify DomesticCat's public constructor parameters: species (from Animal), name (from Pet), meows (from Cat), breed (from DomesticCat)
            var publicConstructor = domesticCatProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(publicConstructor);
            Assert.AreEqual(MethodSignatureModifiers.Public, publicConstructor!.Signature.Modifiers);

            var publicParams = publicConstructor.Signature.Parameters;
            Assert.AreEqual(4, publicParams.Count);
            Assert.AreEqual("species", publicParams[0].Name);
            Assert.AreEqual(typeof(string), publicParams[0].Type.FrameworkType);
            Assert.AreEqual("name", publicParams[1].Name);
            Assert.AreEqual(typeof(string), publicParams[1].Type.FrameworkType);
            Assert.AreEqual("meows", publicParams[2].Name);
            Assert.AreEqual(typeof(bool), publicParams[2].Type.FrameworkType);
            Assert.AreEqual("breed", publicParams[3].Name);
            Assert.AreEqual(typeof(string), publicParams[3].Type.FrameworkType);

            var initializer = publicConstructor.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsTrue(initializer!.IsBase);

            Assert.AreEqual(4, initializer.Arguments.Count); // discriminator "domestic" + species + name + meows
            Assert.AreEqual("\"domestic\"", initializer.Arguments[0].ToDisplayString());
            Assert.AreEqual("species", initializer.Arguments[1].ToDisplayString());
            Assert.AreEqual("name", initializer.Arguments[2].ToDisplayString());
            Assert.AreEqual("meows", initializer.Arguments[3].ToDisplayString());

            // Verify Cat's protected constructor exists and has correct signature
            var catProtectedConstructor = catProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Protected));
            Assert.IsNotNull(catProtectedConstructor);
            Assert.IsTrue(catProtectedConstructor!.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Protected));

            // Cat's protected constructor should have: discriminator + species + name + meows
            var catProtectedParams = catProtectedConstructor.Signature.Parameters;
            Assert.AreEqual(4, catProtectedParams.Count);
            Assert.AreEqual("kind", catProtectedParams[0].Name);
            Assert.AreEqual(typeof(string), catProtectedParams[0].Type.FrameworkType);
            Assert.AreEqual("species", catProtectedParams[1].Name);
            Assert.AreEqual("name", catProtectedParams[2].Name);
            Assert.AreEqual("meows", catProtectedParams[3].Name);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestMultiLevelDiscriminatorConstructorParameterPassthrough(bool basePropertiesRequired)
        {
            // Create a three-level discriminator hierarchy: base → intermediate → derived
            var derivedInputModel = InputFactory.Model(
                "derived",
                discriminatedKind: "derived",
                properties: [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("derivedProperty", InputPrimitiveType.String, isRequired: true)
                ]);

            var intermediateInputModel = InputFactory.Model(
                "intermediate",
                discriminatedKind: "intermediate",
                properties: [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("intermediateProperty", InputPrimitiveType.Boolean, isRequired: basePropertiesRequired)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "derived", derivedInputModel } });

            var baseInputModel = InputFactory.Model(
                "base",
                properties: [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("baseProperty", InputPrimitiveType.String, isRequired: basePropertiesRequired)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "intermediate", intermediateInputModel } });

            MockHelpers.LoadMockGenerator(inputModelTypes: [baseInputModel, intermediateInputModel, derivedInputModel]);

            var intermediateProvider = new ModelProvider(intermediateInputModel);
            var derivedProvider = new ModelProvider(derivedInputModel);

            Assert.IsNotNull(intermediateProvider);
            Assert.IsNotNull(derivedProvider);

            // Verify intermediate model has expected constructor count
            Assert.AreEqual(3, intermediateProvider.Constructors.Count);

            // Get the protected constructor for intermediate model
            var intermediateProtectedCtor = intermediateProvider.Constructors.FirstOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Private) &&
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Protected));

            Assert.IsNotNull(intermediateProtectedCtor, "Intermediate model should have a protected constructor for multi-level discriminator");

            // Verify the base constructor call uses the discriminator parameter, not hardcoded literal
            var initializer = intermediateProtectedCtor!.Signature.Initializer;
            Assert.IsNotNull(initializer, "Protected constructor should have base initializer");
            Assert.IsTrue(initializer!.IsBase, "Initializer should call base constructor");

            // Key validation: first argument should be the discriminator parameter, not hardcoded value
            var kindArgument = initializer!.Arguments[0].ToDisplayString();
            Assert.AreEqual("kind", kindArgument, "Intermediate protected constructor should pass discriminator parameter to base, not hardcode literal");

            // Verify derived model constructor passes discriminator correctly to intermediate
            var derivedCtor = derivedProvider.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(derivedCtor, "Derived model should have a public constructor");

            var derivedInitializer = derivedCtor!.Signature.Initializer;
            Assert.IsNotNull(derivedInitializer, "Derived constructor should have base initializer");
            Assert.IsTrue(derivedInitializer!.IsBase, "Derived initializer should call base constructor");
            Assert.AreEqual(basePropertiesRequired ? 3 : 1, derivedCtor.Signature.Parameters.Count);
            Assert.IsFalse(derivedCtor.Signature.Parameters.Any(p => p.Name == "kind"));
            Assert.AreEqual(basePropertiesRequired ? 3 : 1, derivedInitializer.Arguments.Count);

            // Derived should pass its discriminator value to intermediate constructor
            var derivedKindArgument = derivedInitializer!.Arguments[0].ToDisplayString();
            Assert.AreEqual("\"derived\"", derivedKindArgument, "Derived should pass its discriminator value to intermediate constructor");
        }

        [Test]
        public void TestUpdate_ResetsSerializationProviders()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model("TestModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)]);
            // Use the subclass to ensure we populate serialization providers
            var modelProvider = new TestModelProvider(inputModel, "TestModel");

            var serializationProviders = modelProvider.SerializationProviders;
            Assert.IsNotNull(serializationProviders);
            Assert.AreEqual(1, serializationProviders.Count);

            // Change name
            modelProvider.Update(name: "NewName");
            var newSerializationProviders = modelProvider.SerializationProviders;
            // The serialization providers list reference should be different after update
            Assert.AreNotSame(serializationProviders, newSerializationProviders);
            // Verify our subclass logic ran again
            Assert.AreEqual(1, newSerializationProviders.Count);

            // Change namespace
            modelProvider.Update(@namespace: "NewNamespace");
            var newerSerializationProviders = modelProvider.SerializationProviders;
            // The serialization providers list reference should be different after update
            Assert.AreNotSame(newSerializationProviders, newerSerializationProviders);
            Assert.AreEqual(1, newerSerializationProviders.Count);
        }

        // BuildConstructors returns the cached FullConstructor instance, so invalidating the constructor
        // list on an identity change without invalidating FullConstructor left the stale instance in the
        // rebuilt list. Derived generators mutate the constructors they get back from BuildConstructors,
        // and reusing the same instance caused those mutations to be applied more than once.
        [Test]
        public void TestUpdate_ResetsFullConstructor()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model("TestModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)]);
            var modelProvider = new ModelProvider(inputModel);

            var fullConstructor = modelProvider.FullConstructor;
            Assert.IsTrue(modelProvider.Constructors.Contains(fullConstructor));

            // Change name
            modelProvider.Update(name: "NewName");
            var newFullConstructor = modelProvider.FullConstructor;
            Assert.AreNotSame(fullConstructor, newFullConstructor);
            // The rebuilt constructor list must contain the rebuilt full constructor, not the stale one
            Assert.IsTrue(modelProvider.Constructors.Contains(newFullConstructor));
            Assert.IsFalse(modelProvider.Constructors.Contains(fullConstructor));

            // Change namespace
            modelProvider.Update(@namespace: "NewNamespace");
            var newerFullConstructor = modelProvider.FullConstructor;
            Assert.AreNotSame(newFullConstructor, newerFullConstructor);
            Assert.IsTrue(modelProvider.Constructors.Contains(newerFullConstructor));

            // Re-applying the current identity also invalidates the constructor list because
            // customization metadata and declaration modifiers may have changed.
            modelProvider.Update(name: modelProvider.Name);
            var sameIdentityFullConstructor = modelProvider.FullConstructor;
            Assert.AreNotSame(newerFullConstructor, sameIdentityFullConstructor);
            Assert.IsTrue(modelProvider.Constructors.Contains(sameIdentityFullConstructor));
        }

        // Regression coverage for the duplication that the stale FullConstructor caused: a generator that
        // adds a suppression to the full constructor every time it builds the constructor list must not see
        // its additions accumulate when an identity change triggers a rebuild.
        [Test]
        public void TestUpdate_DoesNotReapplyConstructorMutationsAfterIdentityChange()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model("TestModel", properties: [InputFactory.Property("prop1", InputPrimitiveType.String)]);
            var modelProvider = new MutatingModelProvider(inputModel);

            _ = modelProvider.Constructors;
            Assert.AreEqual(1, modelProvider.FullConstructor.Suppressions.Count);

            modelProvider.Update(name: "NewName");
            _ = modelProvider.Constructors;

            Assert.AreEqual(1, modelProvider.FullConstructor.Suppressions.Count);

            modelProvider.Update(name: modelProvider.Name);
            _ = modelProvider.Constructors;

            Assert.AreEqual(1, modelProvider.FullConstructor.Suppressions.Count);
        }

        // Mimics how ScmModelProvider post-processes the constructors returned from the base implementation.
        private class MutatingModelProvider : ModelProvider
        {
            public MutatingModelProvider(InputModelType inputModel) : base(inputModel)
            {
            }

            protected internal override ConstructorProvider[] BuildConstructors()
            {
                var constructors = base.BuildConstructors();
                foreach (var constructor in constructors)
                {
                    if (ReferenceEquals(constructor, FullConstructor))
                    {
                        var suppression = new SuppressionStatement(null, Snippet.Literal("TEST0001"), "Test suppression.");
                        constructor.Update(suppressions: [suppression, .. constructor.Suppressions]);
                    }
                }
                return constructors;
            }
        }

        private class TestModelProvider : ModelProvider
        {
            private readonly string? _name;

            public TestModelProvider(InputModelType inputModel, string name) : base(inputModel)
            {
                _name = name;
            }

            protected override string BuildName()
                => _name ?? throw new InvalidOperationException("The derived provider has not finished construction.");

            protected override TypeProvider[] BuildSerializationProviders()
            {
                // Add a dummy provider to ensure the list is populated
                return [new Mock<TypeProvider>() { CallBase = true }.Object];
            }
        }

        [Test]
        public async Task BackCompat_AbstractTypeConstructorAccessibility()
        {
            var discriminatorEnum = InputFactory.StringEnum("kindEnum", [("One", "one"), ("Two", "two")]);
            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputFactory.EnumMember.String("One", "one", discriminatorEnum), isRequired: true, isDiscriminator: true),
                    InputFactory.Property("derivedProp", InputPrimitiveType.Int32, isRequired: true)
                ]);
            var inputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", discriminatorEnum, isRequired: false, isDiscriminator: true),
                    InputFactory.Property("baseProp", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "BaseModel") as ModelProvider;

            Assert.IsNotNull(modelProvider);

            // Without ProcessTypeForBackCompatibility, constructor should be private protected
            var privateProtectedConstructor = modelProvider!.Constructors
                .FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Private)
                    && c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Protected)
                    && c.Signature.Parameters.Count == 1);
            Assert.IsNotNull(privateProtectedConstructor, "Expected a private protected constructor before back compat processing");

            // Call ProcessTypeForBackCompatibility to apply backward compatibility logic
            modelProvider.ProcessTypeForBackCompatibility();

            // After ProcessTypeForBackCompatibility, constructor should be public to match last contract
            var publicConstructor = modelProvider.Constructors
                .FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                    && c.Signature.Parameters.Count == 1);
            Assert.IsNotNull(publicConstructor, "Constructor modifier should be changed to public for backward compatibility");
            Assert.AreEqual("baseProp", publicConstructor!.Signature.Parameters[0].Name);
        }

        [Test]
        public async Task BackCompat_ConstructorParameterSwapRestoredBySignatureMatch()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("vmSkuName", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var constructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "name", "vmSkuName" }));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Property?.Name), Is.EqualTo(new[] { "Name", "VmSkuName" }));

            var content = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public async Task BackCompat_ConstructorParameterRenameRestoredBySignatureMatch()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("unchanged", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("newName", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var constructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "unchanged", "oldName" }));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Property?.Name), Is.EqualTo(new[] { "Unchanged", "NewName" }));

            var content = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public async Task BackCompat_ConstructorParameterExactNameNotRenamed()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("unchanged", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("new_name", InputPrimitiveType.String, isRequired: true, isExactName: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var constructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "unchanged", "newName" }));

            var content = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public async Task BackCompat_ConstructorNonExactParameterIsRestoredWithExactRename()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("new_name", InputPrimitiveType.String, isRequired: true, isExactName: true),
                    InputFactory.Property("newCount", InputPrimitiveType.Int32, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var content = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public async Task BackCompat_ConstructorSameTypedNonExactParameterIsRestoredWithExactRename()
        {
            // The last contract published `MockInputModel(string oldUnchanged, string oldName)`. Only the
            // second parameter is exact, so the first - which shares its type - must still be restored.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("unchanged", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("new_name", InputPrimitiveType.String, isRequired: true, isExactName: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var content = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public async Task BackCompat_ConstructorParameterNotRestoredWhenItCollidesWithExactName()
        {
            // The last contract published `MockInputModel(string first, string secondValue)`. The exact
            // parameter keeps the name "secondValue", so restoring the other parameter would duplicate it.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("second_value", InputPrimitiveType.String, isRequired: true, isExactName: true),
                    InputFactory.Property("other", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var content = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public async Task BackCompat_ConstructorAcronymParameterNameIsPreserved()
        {
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("ipv4Address", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var constructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "iPv4Address" }));
        }

        [Test]
        public async Task BackCompat_ConstructorParameterCasingAndRotationRestoredBySignatureMatch()
        {
            var casingModel = InputFactory.Model(
                "CasingModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("vMwareSiteId", InputPrimitiveType.String, isRequired: true),
                ]);
            var rotationModel = InputFactory.Model(
                "RotationModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("third", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("first", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("second", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [casingModel, rotationModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var models = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Where(t => t.Name is "CasingModel" or "RotationModel")
                .ToDictionary(t => t.Name);

            foreach (var model in models.Values)
            {
                model.ProcessTypeForBackCompatibility();
            }

            var casingContent = new TypeProviderWriter(models["CasingModel"]).Write().Content;
            var rotationContent = new TypeProviderWriter(models["RotationModel"]).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile("Casing"), casingContent);
            Assert.AreEqual(Helpers.GetExpectedFromFile("Rotation"), rotationContent);
        }

        [Test]
        public async Task BackCompat_ConstructorParameterChainedRenameRestoredBySignatureMatch()
        {
            // Current ctor is (skuName, name); the last contract was (name, vmName). Restoring position 0 to
            // "name" transiently collides with position 1's current "name", which is itself restored to
            // "vmName" - so both names must still be preserved rather than skipped on the intermediate clash.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input,
                properties:
                [
                    InputFactory.Property("skuName", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            var constructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "name", "vmName" }));
            Assert.That(constructor.Signature.Parameters.Select(p => p.Property?.Name), Is.EqualTo(new[] { "SkuName", "Name" }));

            var content = new TypeProviderWriter(modelProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), content);
        }

        [Test]
        public async Task BackCompat_ConstructorNotRestoredWhenNoChainTarget()
        {
            // The last contract published `MockInputModel(string beta, string alpha, int gamma)`. The current
            // generation reorders the required properties so the public `(alpha, beta)` constructor is not an
            // in-order subsequence to chain to. A standalone constructor would bypass the current
            // constructor's initialization, so the previous constructor is not restored.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("alpha", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("beta", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("gamma", InputPrimitiveType.Int32, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            Assert.IsFalse(
                modelProvider.Constructors.Any(c => c.Signature.Parameters.Count == 3),
                "Expected the previous constructor not to be restored without a chain target.");
        }

        [Test]
        public async Task BackCompat_ConstructorNotRestoredWhenNewRequiredPropertyPreventsChaining()
        {
            // The last contract published `MockInputModel(string workloadProfileType, int minimumCount, int maximumCount)`.
            // The current generation adds a required `name` property, so the current public constructor
            // `(name, workloadProfileType)` is not an in-order subsequence of the previous signature and there
            // is no chain target. A standalone constructor would bypass initialization, so it is not restored.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("workloadProfileType", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("minimumCount", InputPrimitiveType.Int32, isRequired: false),
                    InputFactory.Property("maximumCount", InputPrimitiveType.Int32, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>()
                .Single(t => t.Name == "MockInputModel");

            modelProvider.ProcessTypeForBackCompatibility();

            Assert.IsFalse(
                modelProvider.Constructors.Any(c => c.Signature.Parameters.Count == 3),
                "Expected the previous constructor not to be restored without a chain target.");
        }

        [Test]
        public async Task BackCompat_ParameterlessConstructorRestored()
        {
            // The last contract published a parameterless `protected BaseModel()`. The current generation
            // makes the discriminator required, so the initialization constructor now takes a parameter and
            // the parameterless constructor is dropped. It should be restored, chaining to the private-protected
            // initialization constructor (no public or protected constructor exists on the abstract base).
            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ]);
            var inputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "BaseModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            modelProvider!.ProcessTypeForBackCompatibility();

            var file = new TypeProviderWriter(modelProvider).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_ParameterlessConstructorChainsToPublicConstructor()
        {
            // The last contract published a parameterless `public MockInputModel()`. The current generation
            // makes "name" required, so the public initialization constructor now takes it. The restored
            // parameterless constructor chains to that public constructor (not the internal full constructor).
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            modelProvider!.ProcessTypeForBackCompatibility();

            var file = new TypeProviderWriter(modelProvider).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_RequiredToOptionalConstructorIsRestored()
        {
            // "resources" was required in the last contract (so the initialization constructor
            // accepted it), but the current spec relaxes it to optional which would otherwise drop
            // it from the constructor. The previously published constructor should be restored.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("resources", InputPrimitiveType.String, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            // Before back-compat processing the public constructor only takes "name".
            var publicCtorBefore = modelProvider!.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(publicCtorBefore);
            Assert.AreEqual(1, publicCtorBefore!.Signature.Parameters.Count);

            modelProvider.ProcessTypeForBackCompatibility();

            // After back-compat processing the previously published (name, resources) constructor is restored.
            var restoredCtor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNotNull(restoredCtor, "Expected the (name, resources) constructor to be restored for back compat");
            Assert.AreEqual("name", restoredCtor!.Signature.Parameters[0].Name);
            Assert.AreEqual("resources", restoredCtor.Signature.Parameters[1].Name);
            Assert.IsTrue(restoredCtor.Signature.Parameters[1].Type.Equals(typeof(string)));

            // It chains to the current (name) constructor and assigns the extra property in its body.
            var initializer = restoredCtor.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsFalse(initializer!.IsBase);
            Assert.AreEqual(1, initializer.Arguments.Count);
            Assert.AreEqual("name", initializer.Arguments[0].ToDisplayString());

            var body = restoredCtor.BodyStatements!.ToDisplayString();
            Assert.AreEqual(ParameterValidationType.None, restoredCtor.Signature.Parameters[0].Validation);
            Assert.IsFalse(body.Contains("Argument.AssertNotNull(name"), $"Did not expect duplicated name validation in restored constructor, was: {body}");
            Assert.IsTrue(body.Contains("Resources = resources"), $"Expected the body to assign Resources, was: {body}");
            Assert.AreEqual(ParameterValidationType.AssertNotNull, restoredCtor.Signature.Parameters[1].Validation);

            // Validate the full generated model, including the restored constructor, against the expected output.
            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task BackCompat_ConstructorRelaxedCollectionIsRestored(bool dictionary, bool keepNameRequired)
        {
            var name = InputFactory.Property("name", InputPrimitiveType.String, isRequired: true);
            name.Update(isRequiredInConstructor: keepNameRequired);
            var resources = InputFactory.Property("resources",
                dictionary ? InputFactory.Dictionary(InputPrimitiveType.String) : InputFactory.Array(InputPrimitiveType.String),
                isRequired: true);
            resources.Update(isRequiredInConstructor: false);
            var inputModel = InputFactory.Model("MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties:
                [
                    name,
                    resources,
                    InputFactory.Property("metadata", InputFactory.Dictionary(InputPrimitiveType.String)),
                ]);
            var collectionKind = dictionary ? "Dictionary" : "List";
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(collectionKind));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "MockInputModel");
            var currentConstructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(currentConstructor.Signature.Parameters.Count, Is.EqualTo(keepNameRequired ? 1 : 0));
            Assert.That(modelProvider.Properties.Single(p => p.Name == "Resources").Body.HasSetter, Is.False);

            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2);
            Assert.That(restoredConstructor, Is.Not.Null);
            Assert.That(restoredConstructor!.Signature.Parameters[1].Type.AreNamesEqual(
                new CSharpType(dictionary ? typeof(IDictionary<string, string>) : typeof(IEnumerable<string>))), Is.True);
            Assert.That(restoredConstructor.Signature.Parameters[1].Validation, Is.EqualTo(ParameterValidationType.AssertNotNull));
            Assert.That(restoredConstructor.Signature.Initializer!.IsBase, Is.False);
            Assert.That(restoredConstructor.Signature.Initializer.Arguments.Count, Is.EqualTo(keepNameRequired ? 1 : 0));
            Assert.That(restoredConstructor.BodyStatements!.ToDisplayString(),
                Does.Contain(dictionary ? "Resources = resources" : "Resources = resources.ToList()"));
            Assert.That(new TypeProviderWriter(modelProvider).Write().Content,
                Is.EqualTo(Helpers.GetExpectedFromFile($"{collectionKind},{keepNameRequired}")));
        }

        [Test]
        public async Task BackCompat_ConstructorRelaxedEnumCollectionPreservesBaseInitialization()
        {
            var riskCategory = InputFactory.StringEnum("RiskCategory", [("Safety", "safety")]);
            var targetModel = InputFactory.Model("EvaluationTarget", properties: []);
            var baseModel = InputFactory.Model("EvaluationTaxonomyInput", properties:
                [InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)]);
            var target = InputFactory.Property("target", targetModel, isRequired: true);
            target.Update(isRequiredInConstructor: false);
            var riskCategories = InputFactory.Property("riskCategories", InputFactory.Array(riskCategory), isRequired: true);
            riskCategories.Update(isRequiredInConstructor: false);
            var inputModel = InputFactory.Model("AgentTaxonomyInput",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [target, riskCategories],
                baseModel: baseModel,
                discriminatedKind: "agent");
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, inputModel, targetModel],
                inputEnumTypes: [riskCategory],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "AgentTaxonomyInput");
            var currentConstructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(currentConstructor.Signature.Parameters, Is.Empty);
            Assert.That(currentConstructor.Signature.Initializer!.IsBase, Is.True);
            Assert.That(currentConstructor.Signature.Initializer.Arguments.Single().ToDisplayString(), Does.Contain("agent"));

            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2);
            Assert.That(restoredConstructor.Signature.Initializer!.IsBase, Is.False);
            Assert.That(restoredConstructor.Signature.Initializer.Arguments, Is.Empty);
            using var writer = new CodeWriter();
            writer.WriteConstructor(restoredConstructor);
            Assert.That(writer.ToString(false), Is.EqualTo(Helpers.GetExpectedFromFile()));
        }

        [TestCase("StringModel")]
        [TestCase("BoolModel")]
        [TestCase("IntModel")]
        public async Task BackCompat_ConstructorNotRestoredForRequiredLiteral(string modelName)
        {
            var literalType = modelName switch
            {
                "BoolModel" => InputFactory.Literal.Bool(true),
                "IntModel" => InputFactory.Literal.Int32(3),
                _ => InputFactory.Literal.String("fixed"),
            };
            var inputModel = InputFactory.Model(modelName,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("value", literalType, isRequired: true)]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == modelName);
            var property = modelProvider.Properties.Single();
            Assert.That(property.Type.IsLiteral, Is.True);
            Assert.That(property.Body.HasSetter, Is.False);
            Assert.That(((AutoPropertyBody)property.Body).InitializationExpression, Is.Not.Null);

            modelProvider.ProcessTypeForBackCompatibility();

            Assert.That(modelProvider.Constructors.Any(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1), Is.False);
        }

        [TestCase("generatedAuto", true)]
        [TestCase("localBacking", true)]
        [TestCase("trackingStorage", true)]
        [TestCase("inheritedAuto", false)]
        [TestCase("customGetter", false)]
        [TestCase("methodGetter", false)]
        [TestCase("changedElement", false)]
        [TestCase("incompatibleBacking", false)]
        [TestCase("unassignableBacking", false)]
        public async Task BackCompat_CollectionConstructorRestoredOnlyWhenAssignable(string change, bool shouldRestore)
        {
            var resources = InputFactory.Property("resources", InputFactory.Array(InputPrimitiveType.String), isRequired: true);
            resources.Update(isRequiredInConstructor: false);
            var baseModel = change == "inheritedAuto"
                ? InputFactory.Model("BaseModel", properties: [resources])
                : null;
            var inputModel = InputFactory.Model("MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties: baseModel is null
                    ? [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true), resources]
                    : [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)],
                baseModel: baseModel);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: baseModel is null ? [inputModel] : [baseModel, inputModel],
                compilation: change == "customGetter" ? async () => await Helpers.GetCompilationFromDirectoryAsync() : null,
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync("List",
                    method: nameof(BackCompat_ConstructorRelaxedCollectionIsRestored)));
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "MockInputModel");
            var property = (baseModel is null ? modelProvider : modelProvider.BaseModelProvider!)
                .CanonicalView.Properties.Single(p => p.Name == "Resources");
            if (change == "changedElement")
            {
                property.Update(type: new CSharpType(typeof(IList<int>)));
                property.SynchronizePropertyShape();
            }
            if (change is "methodGetter" or "localBacking" or "trackingStorage")
            {
                property.Update(body: new MethodPropertyBody(Snippet.Return(Snippet.Null)));
            }
            if (change is "localBacking" or "trackingStorage" or "incompatibleBacking" or "unassignableBacking")
            {
                var fieldType = change switch
                {
                    "trackingStorage" => property.Type.PropertyInitializationType,
                    "incompatibleBacking" => new CSharpType(typeof(IList<int>)),
                    "unassignableBacking" => new CSharpType(typeof(HashSet<string>)),
                    _ => property.Type,
                };
                property.BackingField = new FieldProvider(FieldModifiers.Private, fieldType, "_resources", modelProvider);
            }

            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2);
            Assert.That(restoredConstructor is not null, Is.EqualTo(shouldRestore));
            if (restoredConstructor is not null)
            {
                Assert.That(restoredConstructor.Signature.Parameters[1].Type.AreNamesEqual(new CSharpType(typeof(IEnumerable<string>))), Is.True);
                var body = restoredConstructor.BodyStatements!.ToDisplayString();
                Assert.That(body, change == "trackingStorage"
                    ? Does.Contain("_resources =").And.Contain("new global::Sample.ChangeTrackingList<string>")
                    : Does.Contain(change == "localBacking" ? "_resources = resources.ToList()" : "Resources = resources.ToList()"));
            }
        }

        [TestCase("FileDataset", "file", false)]
        [TestCase("FolderDataset", "folder", false)]
        [TestCase("FileDataset", "file", true)]
        public async Task BackCompat_InheritedRequiredToOptionalConstructorIsRestored(string modelName, string discriminator, bool privateBackingField)
        {
            var baseModel = InputFactory.Model(
                "AIProjectDataset",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("dataUri", InputPrimitiveType.Url),
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ]);
            var inputModel = InputFactory.Model(modelName, properties: [], baseModel: baseModel, discriminatedKind: discriminator);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, inputModel],
                lastContractCompilation: async () => (await Helpers.GetCompilationFromDirectoryAsync())
                    .AddReferences(MetadataReference.CreateFromFile(typeof(Uri).Assembly.Location)));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == modelName);
            if (privateBackingField)
            {
                var baseProvider = modelProvider.BaseModelProvider!;
                var property = baseProvider.CanonicalView.Properties.Single(p => p.Name == "DataUri");
                property.BackingField = new FieldProvider(FieldModifiers.Private, property.Type, "_dataUri", baseProvider);
            }
            modelProvider.ProcessTypeForBackCompatibility();

            Assert.That(modelProvider.Constructors.Count(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 0), Is.EqualTo(1));
            var restoredConstructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1);
            var parameter = restoredConstructor.Signature.Parameters.Single();
            Assert.That(parameter.Name, Is.EqualTo("dataUri"));
            Assert.That(parameter.Type.AreNamesEqual(new CSharpType(typeof(Uri))), Is.True);
            Assert.That(parameter.Type.IsNullable, Is.False);
            Assert.That(parameter.Validation, Is.EqualTo(ParameterValidationType.AssertNotNull));
            Assert.That(restoredConstructor.Signature.Initializer!.IsBase, Is.False);
            Assert.That(restoredConstructor.Signature.Initializer.Arguments, Is.Empty);
            Assert.That(restoredConstructor.BodyStatements!.ToDisplayString(), Does.Contain("DataUri = dataUri"));

            var file = new TypeProviderWriter(modelProvider).Write();
            Assert.That(file.Content, Is.EqualTo(Helpers.GetExpectedFromFile(modelName)));
        }

        [TestCase("removed")]
        [TestCase("readOnly")]
        [TestCase("changedType")]
        [TestCase("privateSetter")]
        public async Task BackCompat_InheritedConstructorNotRestoredWhenPropertyCannotBeAssigned(string change)
        {
            var properties = new List<InputModelProperty>
            {
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
            };
            if (change != "removed")
            {
                properties.Add(InputFactory.Property("dataUri", InputPrimitiveType.Url, isReadOnly: change == "readOnly"));
            }
            var baseModel = InputFactory.Model("AIProjectDataset", properties: properties);
            var inputModel = InputFactory.Model("FileDataset", properties: [], baseModel: baseModel, discriminatedKind: "file");

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, inputModel],
                lastContractCompilation: async () => (await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_InheritedRequiredToOptionalConstructorIsRestored)))
                    .AddReferences(MetadataReference.CreateFromFile(typeof(Uri).Assembly.Location)));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "FileDataset");
            if (change == "changedType")
            {
                modelProvider.BaseModelProvider!.CanonicalView.Properties.Single(p => p.Name == "DataUri")
                    .Update(type: new CSharpType(typeof(string)));
            }
            else if (change == "privateSetter")
            {
                modelProvider.BaseModelProvider!.CanonicalView.Properties.Single(p => p.Name == "DataUri")
                    .Update(body: new AutoPropertyBody(true, MethodSignatureModifiers.Private));
            }
            modelProvider.ProcessTypeForBackCompatibility();

            Assert.That(modelProvider.Constructors.Any(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1), Is.False);
        }

        [TestCase("StringFieldDataset")]
        [TestCase("UriFieldDataset")]
        [TestCase("MethodDataset")]
        [TestCase("EventDataset")]
        [TestCase("NestedTypeDataset")]
        public async Task BackCompat_InheritedConstructorNotRestoredWhenCustomMemberHidesProperty(string modelName)
        {
            var baseModel = InputFactory.Model("AIProjectDataset", properties:
                [InputFactory.Property("dataUri", InputPrimitiveType.Url)]);
            var inputModel = InputFactory.Model(modelName, properties: [], baseModel: baseModel);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, inputModel],
                compilation: async () => (await Helpers.GetCompilationFromDirectoryAsync())
                    .AddReferences(MetadataReference.CreateFromFile(typeof(Uri).Assembly.Location)),
                lastContractCompilation: async () => (await Helpers.GetCompilationFromDirectoryAsync(parameters: "LastContract"))
                    .AddReferences(MetadataReference.CreateFromFile(typeof(Uri).Assembly.Location)));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == modelName);
            modelProvider.ProcessTypeForBackCompatibility();

            Assert.That(modelProvider.Constructors.Any(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1), Is.False);
        }

        [TestCase("MessageException", "message", "System.Exception", false)]
        [TestCase("SourceException", "source", "System.Exception", true)]
        [TestCase("MissingException", "missing", "System.Exception", false)]
        [TestCase("HResultException", "hResult", "System.Exception", false)]
        [TestCase("ProtectedHResultException", "hResult", "System.Exception", true)]
        [TestCase("NullableHResultException", "hResult", "System.Exception", false)]
        [TestCase("InheritedSourceException", "source", "System.ArgumentException", true)]
        public async Task BackCompat_ExternalPropertyConstructorRestoredOnlyWhenAssignable(
            string modelName, string propertyName, string externalType, bool shouldRestore)
        {
            var baseModel = InputFactory.Model("ExternalException",
                properties: [InputFactory.Property(propertyName,
                    modelName is "ProtectedHResultException" or "NullableHResultException"
                        ? InputPrimitiveType.Int32 : InputPrimitiveType.String)],
                external: new InputExternalTypeMetadata(externalType, null, null));
            var inputModel = InputFactory.Model(modelName, properties: [], baseModel: baseModel);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == modelName);
            Assert.That(modelProvider.BaseModelProvider, Is.InstanceOf<SystemObjectModelProvider>());
            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1);
            Assert.That(restoredConstructor is not null, Is.EqualTo(shouldRestore));
            if (shouldRestore)
            {
                Assert.That(restoredConstructor!.BodyStatements!.ToDisplayString(),
                    Does.Contain($"{propertyName.ToIdentifierName()} = {propertyName}"));
            }
        }

        [Test]
        public async Task BackCompat_LocalCustomPrivateSetterConstructorIsRestored()
        {
            var inputModel = InputFactory.Model("MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json, properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("resources", InputPrimitiveType.String),
                ]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: "BackCompat_RenamedPropertyConstructorIsRestored_LastContract"));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "MockInputModel");
            modelProvider.ProcessTypeForBackCompatibility();

            Assert.That(modelProvider.Constructors.Any(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2), Is.True);
            var file = new TypeProviderWriter(modelProvider).Write();
            Assert.That(file.Content, Is.EqualTo(Helpers.GetExpectedFromFile(
                method: "BackCompat_RenamedPropertyConstructorIsRestored")));
        }

        [TestCase("StringGenericCounter", true)]
        [TestCase("NestedGenericCounter", true)]
        [TestCase("NullableGenericCounter", true)]
        [TestCase("GeneratedGenericCounter", true)]
        [TestCase("EnumCounter", true)]
        [TestCase("EnumCollectionCounter", true)]
        [TestCase("MismatchedGenericCounter", false)]
        [TestCase("MismatchedNullableCollectionCounter", false)]
        [TestCase("NullableToNonNullableCollectionCounter", false)]
        [TestCase("NonNullableToNullableCollectionCounter", false)]
        [TestCase("NullableArrayCounter", true)]
        [TestCase("NullableToDifferentNullableArrayCounter", false)]
        [TestCase("DifferentNullableToNullableArrayCounter", false)]
        [TestCase("JaggedNullableArrayCounter", true)]
        [TestCase("MismatchedJaggedNullableArrayCounter", false)]
        [TestCase("MismatchedNestedNullableArrayCounter", false)]
        [TestCase("MismatchedMappedNullableArrayCounter", false)]
        [TestCase("ExternalArrayCounter", true)]
        [TestCase("ExternalJaggedArrayCounter", true)]
        [TestCase("ExternalGenericArrayCounter", true)]
        [TestCase("ArrayGenericCounter", true)]
        [TestCase("NullableArrayGenericCounter", true)]
        [TestCase("ExternalArrayGenericCounter", true)]
        [TestCase("JaggedArrayGenericCounter", true)]
        [TestCase("MatrixArrayGenericCounter", true)]
        [TestCase("MismatchedArrayRankCounter", false)]
        [TestCase("MismatchedArrayGenericCounter", false)]
        [TestCase("ExternalVectorOfMatricesCounter", true)]
        [TestCase("ExternalMatrixOfVectorsCounter", true)]
        [TestCase("MismatchedMixedArrayRankCounter", false)]
        public async Task BackCompat_ExternalClrPropertyTypesPermitCompatibleConstructors(string modelName, bool shouldRestore)
        {
            var enumType = new CSharpType(typeof(Sample.External.ExternalKind)).WithUnderlyingEnumType(typeof(string));
            var generatedType = new CSharpType("ExternalValue", "Sample.External",
                false, false, null, [], true, false);
            var (baseType, propertyType) = modelName switch
            {
                "NestedGenericCounter" => (new CSharpType(typeof(Sample.External.GenericIntermediate<string>)),
                    new CSharpType(typeof(List<string>))),
                "NullableGenericCounter" => (new CSharpType(typeof(Sample.External.NullableGenericBase<int>)),
                    new CSharpType(typeof(int?))),
                "GeneratedGenericCounter" => (new CSharpType(typeof(Sample.External.GenericBase<>), generatedType),
                    generatedType),
                "EnumCounter" => (new CSharpType(typeof(Sample.External.EnumBase)), enumType),
                "EnumCollectionCounter" => (new CSharpType(typeof(Sample.External.GenericBase<List<Sample.External.ExternalKind>>)),
                    new CSharpType(typeof(List<>), enumType)),
                "MismatchedGenericCounter" => (new CSharpType(typeof(Sample.External.GenericBase<int>)),
                    new CSharpType(typeof(string))),
                "MismatchedNullableCollectionCounter" => (new CSharpType(typeof(Sample.External.GenericIntermediate<int>)),
                    new CSharpType(typeof(List<int?>))),
                "NullableToNonNullableCollectionCounter" => (new CSharpType(typeof(Sample.External.GenericIntermediate<int>)),
                    new CSharpType(typeof(List<int>))),
                "NonNullableToNullableCollectionCounter" => (new CSharpType(typeof(Sample.External.GenericIntermediate<int?>)),
                    new CSharpType(typeof(List<int?>))),
                "NullableArrayCounter" or "NullableToDifferentNullableArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<int?[]>)), new CSharpType(typeof(int?[]))),
                "DifferentNullableToNullableArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<long?[]>)), new CSharpType(typeof(long?[]))),
                "JaggedNullableArrayCounter" or "MismatchedJaggedNullableArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<int?[][]>)), new CSharpType(typeof(int?[][]))),
                "MismatchedNestedNullableArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<List<int?[]>>)), new CSharpType(typeof(List<int?[]>))),
                "MismatchedMappedNullableArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<long?[]>)), new CSharpType(typeof(int?[]))),
                "ExternalArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<Sample.External.ExternalValue[]>)),
                    new CSharpType(typeof(Sample.External.ExternalValue[]))),
                "ExternalJaggedArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<Sample.External.ExternalValue[][]>)),
                    new CSharpType(typeof(Sample.External.ExternalValue[][]))),
                "ExternalGenericArrayCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<List<Sample.External.ExternalValue>[]>)),
                    new CSharpType(typeof(List<Sample.External.ExternalValue>[]))),
                "ArrayGenericCounter" or "MismatchedArrayRankCounter" or "MismatchedArrayGenericCounter" => (
                    new CSharpType(typeof(Sample.External.ArrayBase<int>)), new CSharpType(typeof(int[]))),
                "NullableArrayGenericCounter" => (
                    new CSharpType(typeof(Sample.External.ArrayBase<int?>)), new CSharpType(typeof(int?[]))),
                "ExternalArrayGenericCounter" => (
                    new CSharpType(typeof(Sample.External.ArrayBase<>), generatedType),
                    new CSharpType(typeof(Sample.External.ExternalValue[]))),
                "JaggedArrayGenericCounter" => (
                    new CSharpType(typeof(Sample.External.JaggedArrayBase<int>)), new CSharpType(typeof(int[][]))),
                "MatrixArrayGenericCounter" => (
                    new CSharpType(typeof(Sample.External.MatrixArrayBase<int>)), new CSharpType(typeof(int[,]))),
                "ExternalVectorOfMatricesCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<Sample.External.ExternalValue[][,]>)),
                    new CSharpType(typeof(Sample.External.ExternalValue[][,]))),
                "ExternalMatrixOfVectorsCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<Sample.External.ExternalValue[,][]>)),
                    new CSharpType(typeof(Sample.External.ExternalValue[,][]))),
                "MismatchedMixedArrayRankCounter" => (
                    new CSharpType(typeof(Sample.External.GenericBase<int[][,]>)), new CSharpType(typeof(int[][,]))),
                _ => (new CSharpType(typeof(Sample.External.GenericBase<string>)), new CSharpType(typeof(string))),
            };
            var baseModel = InputFactory.Model("ExternalBase",
                properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var inputModel = InputFactory.Model(modelName, properties: [], baseModel: baseModel);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, inputModel],
                createModelCore: input => input == baseModel
                    ? new SystemObjectModelProvider(baseType, input) : new ModelProvider(input),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == modelName);
            var property = modelProvider.BaseModelProvider!.CanonicalView.Properties.Single(p => p.Name == "Value");
            property.Update(type: propertyType);
            property.SynchronizePropertyShape();
            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1);
            Assert.That(restoredConstructor is not null, Is.EqualTo(shouldRestore));
            if (shouldRestore)
            {
                Assert.That(restoredConstructor!.Signature.Parameters.Single().Type.AreNamesEqual(propertyType), Is.True);
                if (propertyType.IsArray)
                {
                    Assert.That(restoredConstructor.Signature.Parameters.Single().Type.Equals(propertyType), Is.True);
                }
                Assert.That(restoredConstructor.BodyStatements!.ToDisplayString(), Does.Contain("Value = value"));
                if (modelName is "ExternalVectorOfMatricesCounter" or "ExternalMatrixOfVectorsCounter")
                {
                    using var writer = new CodeWriter();
                    writer.WriteConstructor(restoredConstructor);
                    Assert.That(writer.ToString(false), Is.EqualTo(Helpers.GetExpectedFromFile(modelName)));
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BackCompat_NestedNullableValueConstructorChecksBackingField(bool incompatibleBackingField)
        {
            var inputModel = InputFactory.Model("MockInputModel", properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("values", InputFactory.Array(new InputNullableType(InputPrimitiveType.Int32))),
                ]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "MockInputModel");
            var property = modelProvider.CanonicalView.Properties.Single(p => p.Name == "Values");
            property.Update(type: new CSharpType(typeof(List<int?>)), body: new AutoPropertyBody(true));
            property.SynchronizePropertyShape();
            if (incompatibleBackingField)
            {
                property.BackingField = new FieldProvider(
                    FieldModifiers.Private, new CSharpType(typeof(List<int>)), "_values", modelProvider);
            }
            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2);
            Assert.That(restoredConstructor is not null, Is.EqualTo(!incompatibleBackingField));
            if (restoredConstructor is not null)
            {
                Assert.That(restoredConstructor.Signature.Parameters[1].Type.Equals(new CSharpType(typeof(List<int?>))), Is.True);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BackCompat_NestedNullableValueConstructorChecksChainedParameter(bool compatibleParameter)
        {
            var inputModel = InputFactory.Model("MockInputModel", properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String),
                    InputFactory.Property("values", InputFactory.Array(new InputNullableType(InputPrimitiveType.Int32)), isRequired: true),
                ]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_NestedNullableValueConstructorChecksBackingField)));
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "MockInputModel");
            var parameter = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Single();
            parameter.Update(type: compatibleParameter ? new CSharpType(typeof(List<int?>)) : new CSharpType(typeof(List<int>)));
            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2);
            Assert.That(restoredConstructor is not null, Is.EqualTo(compatibleParameter));
            if (restoredConstructor is not null)
            {
                Assert.That(restoredConstructor.Signature.Parameters[1].Type.Equals(new CSharpType(typeof(List<int?>))), Is.True);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BackCompat_NullableArrayConstructorChecksBackingField(bool incompatibleBackingField)
        {
            var inputModel = InputFactory.Model("MockInputModel", properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("values", InputFactory.Array(new InputNullableType(InputPrimitiveType.Int32))),
                ]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "MockInputModel");
            var property = modelProvider.CanonicalView.Properties.Single(p => p.Name == "Values");
            property.Update(type: new CSharpType(typeof(int?[])), body: new AutoPropertyBody(true));
            property.SynchronizePropertyShape();
            if (incompatibleBackingField)
            {
                property.BackingField = new FieldProvider(
                    FieldModifiers.Private, new CSharpType(typeof(long?[])), "_values", modelProvider);
            }
            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2);
            Assert.That(restoredConstructor is not null, Is.EqualTo(!incompatibleBackingField));
            if (restoredConstructor is not null)
            {
                Assert.That(restoredConstructor.Signature.Parameters[1].Type.Equals(new CSharpType(typeof(int?[]))), Is.True);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BackCompat_NullableArrayConstructorChecksChainedParameter(bool compatibleParameter)
        {
            var inputModel = InputFactory.Model("MockInputModel", properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String),
                    InputFactory.Property("values", InputFactory.Array(new InputNullableType(InputPrimitiveType.Int32)), isRequired: true),
                ]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_NullableArrayConstructorChecksBackingField)));
            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == "MockInputModel");
            var parameter = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Single();
            parameter.Update(type: compatibleParameter ? new CSharpType(typeof(int?[])) : new CSharpType(typeof(long?[])));
            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 2);
            Assert.That(restoredConstructor is not null, Is.EqualTo(compatibleParameter));
            if (restoredConstructor is not null)
            {
                Assert.That(restoredConstructor.Signature.Parameters[1].Type.Equals(new CSharpType(typeof(int?[]))), Is.True);
            }
        }

        [Test]
        public async Task BackCompat_ConstructorNotRestoredWhenPropertyRemoved()
        {
            // "resources" existed in the last contract constructor but has been removed entirely from
            // the current spec, so the previous constructor cannot be safely restored.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            modelProvider!.ProcessTypeForBackCompatibility();

            var twoParamPublicCtor = modelProvider.Constructors.FirstOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNull(twoParamPublicCtor, "The constructor should not be restored when a property was removed");

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ConstructorParameterNormalizesDateTimeSuffix()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "DateTimeModel",
                usage: InputModelTypeUsage.Input,
                properties: [InputFactory.Property("StartTime", dateTime, isRequired: true)]);

            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel]);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().Single();
            var constructor = modelProvider.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.AreEqual("startsOn", constructor.Signature.Parameters.Single().Name);

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_ConstructorParameterPreservesDateTimeSuffix()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var inputModel = InputFactory.Model(
                "DateTimeModel",
                usage: InputModelTypeUsage.Input,
                properties: [InputFactory.Property("StartTime", dateTime, isRequired: true)]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.OfType<ModelProvider>().Single();
            modelProvider.ProcessTypeForBackCompatibility();

            var constructor = modelProvider.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.AreEqual("startTime", constructor.Signature.Parameters.Single().Name);

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_ConstructorNotRestoredWhenLastContractMissing()
        {
            // No last contract exists for the model, so nothing should be restored.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("resources", InputPrimitiveType.String, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);
            Assert.IsNull(modelProvider!.LastContractView);

            modelProvider.ProcessTypeForBackCompatibility();

            var twoParamPublicCtor = modelProvider.Constructors.FirstOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNull(twoParamPublicCtor);

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_OptionalValueTypeConstructorParameterIsRestored()
        {
            // "count" was a required value type in the last contract, so the initialization constructor
            // accepted it. Relaxing it to optional drops it; the previously published constructor is
            // restored, and because it is a value type no null validation is emitted.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            modelProvider!.ProcessTypeForBackCompatibility();

            var restoredCtor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNotNull(restoredCtor, "Expected the (name, count) constructor to be restored for back compat");
            Assert.AreEqual("count", restoredCtor!.Signature.Parameters[1].Name);
            // The restored parameter keeps the previously published non-nullable value type.
            Assert.IsTrue(restoredCtor.Signature.Parameters[1].Type.Equals(typeof(int)));
            Assert.AreEqual(ParameterValidationType.None, restoredCtor.Signature.Parameters[1].Validation);

            var body = restoredCtor.BodyStatements!.ToDisplayString();
            Assert.IsTrue(body.Contains("Count = count"), $"Expected the body to assign Count, was: {body}");
            // Value types never emit a null check.
            Assert.IsFalse(body.Contains("AssertNotNull(count"), $"Did not expect null validation for a value type, was: {body}");

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase("NullableCounter", false, true)]
        [TestCase("NonNullableCounter", false, false)]
        [TestCase("DerivedNullableCounter", false, true)]
        [TestCase("DerivedNonNullableCounter", false, false)]
        [TestCase("NullableCounter", true, false)]
        [TestCase("DerivedNullableCounter", true, true)]
        public async Task BackCompat_NullableValueTypeConstructorRestoredOnlyWhenAssignable(
            string modelName, bool privateBackingField, bool shouldRestore)
        {
            var inherited = modelName.StartsWith("Derived", StringComparison.Ordinal);
            var baseModel = inherited
                ? InputFactory.Model(modelName["Derived".Length..],
                    usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                    properties: [InputFactory.Property("count", InputPrimitiveType.Int32)])
                : null;
            var inputModel = InputFactory.Model(modelName,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties: inherited ? [] : [InputFactory.Property("count", InputPrimitiveType.Int32)],
                baseModel: baseModel);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: baseModel is null ? [inputModel] : [baseModel, inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ModelProvider>().Single(t => t.Name == modelName);
            modelProvider.BaseModelProvider?.ProcessTypeForBackCompatibility();
            var propertyProvider = modelProvider.BaseModelProvider ?? modelProvider;
            var property = propertyProvider.CanonicalView.Properties.Single(p => p.Name == "Count");
            if (privateBackingField)
            {
                property.BackingField = new FieldProvider(
                    FieldModifiers.Private, new CSharpType(typeof(int)), "_count", propertyProvider);
            }
            modelProvider.ProcessTypeForBackCompatibility();

            var restoredConstructor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1);
            Assert.That(restoredConstructor is not null, Is.EqualTo(shouldRestore));
            if (shouldRestore)
            {
                Assert.That(restoredConstructor!.Signature.Parameters.Single().Type.IsNullable, Is.True);
                Assert.That(restoredConstructor.BodyStatements!.ToDisplayString(), Does.Contain("Count = count"));
            }
        }

        [Test]
        public async Task BackCompat_RenamedPropertyConstructorIsRestored()
        {
            // The spec property "resources" is renamed to "ResourceList" via a [CodeGenMember]
            // customization. The previously published constructor's "resources" parameter must still
            // be matched to the renamed property (via its OriginalName) so the constructor is restored.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("resources", InputPrimitiveType.String, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: "BackCompat_RenamedPropertyConstructorIsRestored_LastContract"));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            modelProvider!.ProcessTypeForBackCompatibility();

            var restoredCtor = modelProvider.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNotNull(restoredCtor, "Expected the (name, resources) constructor to be restored for back compat");
            // The restored parameter keeps the previously published (pre-rename) name.
            Assert.AreEqual("resources", restoredCtor!.Signature.Parameters[1].Name);

            // The body assigns the current, renamed property.
            var body = restoredCtor.BodyStatements!.ToDisplayString();
            Assert.IsTrue(body.Contains("ResourceList = resources"), $"Expected the body to assign the renamed property, was: {body}");

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(".txt")]
        [TestCase(".xml")]
        public async Task BackCompat_ConstructorNotRestoredWhenRemovalAcceptedInBaseline(string baselineExtension)
        {
            // "resources" was required in the last contract and is now optional, which would normally
            // cause the previous (name, resources) constructor to be restored. However its removal is
            // accepted in the ApiCompat baseline (tested in both the txt and xml formats), so the
            // constructor must not be resurrected.
            var baseline = Helpers.GetApiCompatBaselineFromFile(fileExtension: baselineExtension);

            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("resources", InputPrimitiveType.String, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: "BackCompat_ConstructorNotRestoredWhenRemovalAcceptedInBaseline_LastContract"),
                apiCompatBaseline: baseline);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            modelProvider!.ProcessTypeForBackCompatibility();

            // The (name, resources) constructor removal is accepted in the baseline, so it is not restored.
            var restoredCtor = modelProvider.Constructors.FirstOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNull(restoredCtor, "The constructor should not be restored when its removal is accepted in the baseline");

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_RenamedAbstractBaseConstructorNotRestoredWhenRemovalAcceptedInBaseline()
        {
            // The last contract published a public `BaseModel(string createdOn)` on an abstract base. The
            // current generation produces a `private protected BaseModel(string kind)`. Without the baseline
            // filter, the rename pass would restore the previous "createdOn" name and the base promotion would
            // re-publish the constructor - but its removal is accepted in the ApiCompat baseline, so it must
            // not be resurrected, and the current parameter must keep its name.
            var baseline = Helpers.GetApiCompatBaselineFromFile();

            var derivedInputModel = InputFactory.Model(
                "DerivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ]);
            var inputModel = InputFactory.Model(
                "BaseModel",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                apiCompatBaseline: baseline);

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "BaseModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            modelProvider!.ProcessTypeForBackCompatibility();

            // The baseline-accepted removal must not be promoted back to a public constructor.
            Assert.IsFalse(
                modelProvider.Constructors.Any(c =>
                    c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 1),
                "The abstract-base constructor should not be promoted to public when its removal is accepted in the baseline.");

            // The current initialization constructor must keep its parameter name (not renamed to "createdOn").
            var initConstructor = modelProvider.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Private)
                && c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Protected));
            Assert.AreEqual("kind", initConstructor.Signature.Parameters[0].Name);
        }

        [Test]
        public async Task BackCompat_ConstructorNotRestoredWhenReplacedByCustomCode()
        {
            // "resources" was required in the last contract and is now optional, which would normally
            // cause the previous (name, resources) constructor to be restored. Here the user has replaced
            // that constructor with their own custom implementation, so the generator must not add a
            // colliding back-compat overload.
            var inputModel = InputFactory.Model(
                "MockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("resources", InputPrimitiveType.String, isRequired: false),
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: "BackCompat_ConstructorNotRestoredWhenReplacedByCustomCode"),
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: "BackCompat_ConstructorNotRestoredWhenReplacedByCustomCode_LastContract"));

            var modelProvider = CodeModelGenerator.Instance.OutputLibrary.TypeProviders.SingleOrDefault(t => t.Name == "MockInputModel") as ModelProvider;
            Assert.IsNotNull(modelProvider);

            // The custom (name, resources) constructor lives in the canonical view.
            var customCtor = modelProvider!.CanonicalView.Constructors.SingleOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNotNull(customCtor, "Expected the custom (name, resources) constructor to be present");

            modelProvider.ProcessTypeForBackCompatibility();

            // Because the custom code already provides the (name, resources) constructor, the generator
            // must not restore a colliding overload of its own.
            var restoredCtor = modelProvider.Constructors.FirstOrDefault(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && c.Signature.Parameters.Count == 2);
            Assert.IsNull(restoredCtor, "The constructor should not be restored when it is replaced by custom code");

            var writer = new TypeProviderWriter(modelProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestBuildProperties_WithObjectAdditionalPropertiesBackwardCompatibility()
        {
            // Create a model with unknown additional properties (which would normally generate BinaryData)
            var inputModel = InputFactory.Model(
                "TestModel",
                usage: InputModelTypeUsage.Input,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String, isRequired: true)],
                additionalProperties: InputPrimitiveType.Any);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.IsNotNull(modelProvider);
            Assert.IsNotNull(modelProvider!.Properties);

            // Verify that AdditionalProperties property exists and has object type for backward compatibility
            var additionalPropertiesProperty = modelProvider.Properties.FirstOrDefault(p => p.Name == "AdditionalProperties");
            Assert.IsNotNull(additionalPropertiesProperty, "AdditionalProperties property should be generated");
            Assert.IsTrue(additionalPropertiesProperty!.IsAdditionalProperties, "Property should be marked as additional properties");

            // Verify the type is IDictionary<string, object> for backward compatibility
            var propertyType = additionalPropertiesProperty.Type;
            Assert.IsTrue(propertyType.IsDictionary, "Property should be a dictionary type");
            Assert.AreEqual(2, propertyType.Arguments.Count, "Dictionary should have 2 type arguments");
            Assert.AreEqual(typeof(string), propertyType.Arguments[0].FrameworkType, "Key type should be string");
            Assert.AreEqual(typeof(object), propertyType.Arguments[1].FrameworkType, "Value type should be object for backward compatibility");
        }

        [Test]
        public async Task TestBuildProperties_NonPublicObjectAdditionalPropertiesNotUsedForBackwardCompatibility()
        {
            var inputModel = InputFactory.Model(
                "TestModel",
                usage: InputModelTypeUsage.Input,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String, isRequired: true)],
                additionalProperties: InputPrimitiveType.Any);

            await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);

            Assert.IsNotNull(modelProvider);

            // The last contract's object AdditionalProperties property is non-public, so it is not part of the
            // contract and must not force object additional properties; BinaryData is preserved.
            var additionalPropertiesProperty = modelProvider!.Properties.FirstOrDefault(p => p.Name == "AdditionalProperties");
            Assert.IsNotNull(additionalPropertiesProperty, "AdditionalProperties property should be generated");

            var propertyType = additionalPropertiesProperty!.Type;
            Assert.IsTrue(propertyType.IsDictionary, "Property should be a dictionary type");
            Assert.AreEqual(typeof(string), propertyType.Arguments[0].FrameworkType, "Key type should be string");
            Assert.AreEqual(typeof(BinaryData), propertyType.Arguments[1].FrameworkType, "Value type should stay BinaryData");
        }

        [TestCase(InputModelTypeUsage.Output | InputModelTypeUsage.Xml, false, TestName = "XmlOnly_OutputOnly_NoField")]
        [TestCase(InputModelTypeUsage.Input | InputModelTypeUsage.Xml, false, TestName = "XmlOnly_Input_NoField")]
        [TestCase(InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml, false, TestName = "XmlOnly_InputAndOutput_NoField")]
        [TestCase(InputModelTypeUsage.Output | InputModelTypeUsage.Json | InputModelTypeUsage.Xml, true, TestName = "JsonAndXml_Output_HasField")]
        [TestCase(InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json | InputModelTypeUsage.Xml, true, TestName = "JsonAndXml_InputAndOutput_HasField")]
        [TestCase(InputModelTypeUsage.Output | InputModelTypeUsage.Json, true, TestName = "JsonOnly_Output_HasField")]
        public void TestBuildRawDataField_BasedOnUsage(InputModelTypeUsage usage, bool shouldHaveField)
        {
            var inputModel = InputFactory.Model(
                "TestModel",
                usage: usage,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModelTypes: [inputModel]);

            var modelProvider = new ModelProvider(inputModel);

            var rawDataField = modelProvider.Fields.FirstOrDefault(f => f.Name == "_additionalBinaryDataProperties");
            if (shouldHaveField)
            {
                Assert.IsNotNull(rawDataField, "Expected _additionalBinaryDataProperties field to be generated");
            }
            else
            {
                Assert.IsNull(rawDataField, "Expected _additionalBinaryDataProperties field to NOT be generated for XML-only models");
            }
        }

        [TearDown]
        public void CleanUp()
        {
            if (_projectDir != null && Directory.Exists(_projectDir))
            {
                Directory.Delete(_projectDir, true);
            }
        }
    }
}
