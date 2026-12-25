// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPHTTP IPIO

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;
using ScmModel = Microsoft.TypeSpec.Generator.ClientModel.Providers.ScmModelProvider;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.ScmModelProvider
{
    public class ScmModelProviderTests
    {
        [TestCase("JSONModelWriteCore", false, InputModelTypeUsage.Json, "JSONModelWriteCore", "Payload")]
        [TestCase("JSONModelWriteCore", true, InputModelTypeUsage.Json, "JSONModelWriteCore", "Payload")]
        [TestCase("JSONModelCreateCore", false, InputModelTypeUsage.Json, "JSONModelCreateCore", "Payload")]
        [TestCase("JSONModelCreateCore", true, InputModelTypeUsage.Json, "JSONModelCreateCore", "Payload")]
        [TestCase("XMLModelWriteCore", false, InputModelTypeUsage.Xml, "XMLModelWriteCore", "Payload")]
        [TestCase("XMLModelWriteCore", true, InputModelTypeUsage.Xml, "XMLModelWriteCore", "Payload")]
        [TestCase("JSONModelWriteCore", false, InputModelTypeUsage.Xml, "JsonModelWriteCore", "Payload")]
        [TestCase("XMLModelWriteCore", false, InputModelTypeUsage.Json, "XmlModelWriteCore", "Payload")]
        [TestCase("DeserializeHTTPModel", false, InputModelTypeUsage.Json, "DeserializeHTTPModel", "HTTPModel")]
        [TestCase("DeserializeHTTPModel", false, InputModelTypeUsage.Xml, "DeserializeHTTPModel", "HTTPModel")]
        public async Task AcronymCorrectionsReserveSerializationMembers(
            string name, bool typeName, InputModelTypeUsage format, string expectedName, string modelName)
        {
            var property = InputFactory.Property(typeName ? "value" : name, InputPrimitiveType.String, wireName: "wire-value");
            var input = InputFactory.Model(typeName ? name : modelName, properties: [property],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | format);
            MockHelpers.LoadMockGenerator(inputModels: () => [input]);
            var generator = ScmCodeModelGenerator.Instance;
            var model = generator.TypeFactory.CreateModel(input)!;
            await CompileSerializationOutputAsync();

            Assert.AreEqual(typeName ? expectedName : modelName == "HTTPModel" ? "HttpModel" : modelName, model.Name);
            Assert.AreEqual(typeName ? "Value" : expectedName, model.Properties.Single(property => property.WireInfo?.SerializedName == "wire-value").Name);
            Assert.AreSame(model, generator.TypeFactory.CSharpTypeMap[model.Type]);
            Assert.AreEqual("wire-value", property.SerializedName);
        }

        [TestCase("ActiveHTTPItems", "ActiveHttpItems")]
        [TestCase("TryResolveHTTPItemsArray", "TryResolveHttpItemsArray")]
        [TestCase("OtherHTTPValue", "OtherHttpValue")]
        public async Task DynamicCollectionHelpersReserveCorrectedProperties(string name, string expectedName)
        {
            var item = InputFactory.Model("Item", isDynamicModel: true,
                properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var model = InputFactory.Model("Payload", isDynamicModel: true, properties:
            [
                InputFactory.Property("HttpItems", InputFactory.Array(item)),
                InputFactory.Property(name, InputPrimitiveType.String, wireName: "wire-value")
            ]);
            MockHelpers.LoadMockGenerator(inputModels: () => [item, model]);
            var provider = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(model)!;

            await CompileSerializationOutputAsync();

            Assert.IsTrue(provider.Properties.Any(property => property.Name == expectedName && property.WireInfo?.SerializedName == "wire-value"));
            var serialization = provider.SerializationProviders.OfType<MrwSerializationTypeDefinition>().Single();
            var identifiers = serialization.Methods.Where(method => method.Signature.ExplicitInterface is null)
                .Select(method => method.Signature.Name).ToArray();
            Assert.IsFalse(identifiers.Contains(expectedName));
            Assert.IsTrue(identifiers.Any(value => value.StartsWith("ActiveHttpItems", StringComparison.Ordinal)));
            Assert.IsTrue(identifiers.Any(value => value.StartsWith("TryResolveHttpItemsArray", StringComparison.Ordinal)));
        }

        [Test]
        public async Task PropertyFallbackReservesEveryCandidate([Values(false, true)] bool legacyTaken)
        {
            var property = InputFactory.Property("sourceIpHTTPAddress", InputPrimitiveType.String, wireName: "source");
            var properties = new List<InputModelProperty>
            {
                property,
                InputFactory.Property("SourceIpHTTPAddress", InputPrimitiveType.String, isExactName: true, wireName: "original"),
                InputFactory.Property("SourceIPHttpAddress", InputPrimitiveType.String, isExactName: true, wireName: "canonical")
            };
            if (legacyTaken)
            {
                properties.Add(InputFactory.Property("SourceIPHTTPAddress", InputPrimitiveType.String, isExactName: true, wireName: "legacy"));
            }
            var input = InputFactory.Model("Payload", properties: properties);
            MockHelpers.LoadMockGenerator(inputModels: () => [input]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;

            await CompileSerializationOutputAsync();

            Assert.AreEqual(legacyTaken ? "SourceIpHTTPAddress1" : "SourceIPHTTPAddress",
                model.Properties.Single(value => value.WireInfo?.SerializedName == "source").Name);
            CollectionAssert.AllItemsAreUnique(model.Properties.Select(value => value.Name).ToArray());
            CollectionAssert.AreEquivalent(properties.Select(value => value.SerializedName),
                model.Properties.Where(value => value.WireInfo is not null).Select(value => value.WireInfo!.SerializedName));
        }

        [TestCase(InputModelTypeUsage.Json)]
        [TestCase(InputModelTypeUsage.Xml)]
        public async Task TypeCorrectionReservesUnchangedSerializerProperty(InputModelTypeUsage format)
        {
            var input = InputFactory.Model("HTTPModel", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | format,
                properties: [InputFactory.Property("DeserializeHttpModel", InputPrimitiveType.String, wireName: "value")]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input]);
            var provider = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;

            await CompileSerializationOutputAsync();

            Assert.AreEqual("HTTPModel", provider.Name);
            Assert.IsTrue(provider.Properties.Any(property => property.Name == "DeserializeHttpModel"));
        }

        [Test]
        public async Task ModelFallbackRechecksTypeDependentSerializationNames([Values(false, true)] bool reverseOrder)
        {
            var input = InputFactory.Model("ECDHRequest", properties:
                [InputFactory.Property("DeserializeECDiffieHellmanRequest", InputPrimitiveType.String, wireName: "value")]);
            var other = InputFactory.Model("ECDiffieHellmanContent", properties: []);
            MockHelpers.LoadMockGenerator(inputModels: () => reverseOrder ? [other, input] : [input, other]);
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(input)!;
            var sibling = factory.CreateModel(other)!;

            await CompileSerializationOutputAsync();

            Assert.AreEqual("ECDiffieHellmanRequest1", model.Name);
            Assert.AreEqual("ECDiffieHellmanContent", sibling.Name);
            Assert.AreNotEqual(model.Type, sibling.Type);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.IsTrue(model.Properties.Any(property =>
                property.Name == "DeserializeECDiffieHellmanRequest" && property.WireInfo?.SerializedName == "value"));
        }

        [Test]
        public async Task DirectModelMappingPrecedesProjectedClient([Values(false, true)] bool clientFirst)
        {
            var input = InputFactory.Model("IpAddress", @namespace: "Sample",
                properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var inputClient = InputFactory.Client("HTTPClient");
            Compilation? customization = null;
            await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input], clients: () => [inputClient],
                compilation: async () => customization = await Helpers.GetCompilationFromDirectoryAsync());
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var client = clientFirst ? factory.CreateClient(inputClient)! : null;
            var model = factory.CreateModel(input)!;
            client ??= factory.CreateClient(inputClient)!;

            Assert.AreEqual("HttpClient", model.Name);
            Assert.IsNotNull(model.CustomCodeView);
            Assert.IsNull(client.CustomCodeView);
            Assert.AreNotEqual(model.Type, client.Type);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(client, factory.CSharpTypeMap[client.Type]);
            await CompileSerializationOutputAsync(customization!.SyntaxTrees.Where(tree =>
                tree.FilePath.EndsWith("HttpClient.cs", StringComparison.Ordinal)));
        }

        [Test]
        public async Task PublishedDeclarationsPrecedeProvisionalClientNames(
            [Values(false, true)] bool enumType, [Values(false, true)] bool clientFirst)
        {
            var modelInput = InputFactory.Model("IpIOStream", @namespace: "Sample",
                properties: [InputFactory.Property("PublishedValue", InputPrimitiveType.String)]);
            var enumInput = InputFactory.StringEnum("IpIOStream", [("PublishedValue", "published")],
                clientNamespace: "Sample");
            var clientInput = InputFactory.Client("IPIoStream");
            await MockHelpers.LoadMockGeneratorAsync(inputModels: () => enumType ? [] : [modelInput],
                inputEnums: () => enumType ? [enumInput] : [], clients: () => [clientInput],
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync(enumType ? "Enum" : "Model"));
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var client = clientFirst ? factory.CreateClient(clientInput) : null;
            TypeProvider declaration = enumType ? factory.CreateEnum(enumInput)! : factory.CreateModel(modelInput)!;
            client ??= factory.CreateClient(clientInput)!;

            await CompileSerializationOutputAsync([CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile(enumType ? "Enum" : "Model"))]);

            Assert.AreEqual("IPIOStream", declaration.Name);
            Assert.AreEqual("IPIoStream", client.Name);
            Assert.IsNotNull(declaration.LastContractView);
            Assert.IsNull(client.LastContractView);
            Assert.AreNotEqual(declaration.Type, client.Type);
            Assert.AreSame(declaration, factory.CSharpTypeMap[declaration.Type]);
            Assert.AreSame(client, factory.CSharpTypeMap[client.Type]);
        }

        [Test]
        public async Task NewDeclarationsDoNotClaimPublishedClientNames(
            [Values(false, true)] bool enumType, [Values(false, true)] bool clientFirst)
        {
            var modelInput = InputFactory.Model("IPIoStream", @namespace: "Sample", properties: []);
            var enumInput = InputFactory.StringEnum("IPIoStream", [("Value", "value")], clientNamespace: "Sample");
            var clientInput = InputFactory.Client("IPIOStream", isExactName: true);
            await MockHelpers.LoadMockGeneratorAsync(inputModels: () => enumType ? [] : [modelInput],
                inputEnums: () => enumType ? [enumInput] : [], clients: () => [clientInput],
                lastContractCompilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var client = clientFirst ? factory.CreateClient(clientInput) : null;
            TypeProvider declaration = enumType ? factory.CreateEnum(enumInput)! : factory.CreateModel(modelInput)!;
            client ??= factory.CreateClient(clientInput)!;

            await CompileSerializationOutputAsync();

            Assert.AreEqual("IPIoStream1", declaration.Name);
            Assert.AreEqual("IPIOStream", client.Name);
            Assert.IsNull(declaration.LastContractView);
            Assert.IsNotNull(client.LastContractView);
            Assert.AreNotEqual(declaration.Type, client.Type);
        }

        private static async Task CompileSerializationOutputAsync(IEnumerable<SyntaxTree>? customization = null)
        {
            var files = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .Where(provider => provider is not Utf8JsonBinaryContentDefinition and not BinaryContentHelperDefinition)
                .SelectMany(provider => new[] { provider }.Concat(provider.SerializationProviders)).Distinct()
                .Select(provider => new TypeProviderWriter(provider).Write()).ToArray();
            var compilation = await Helpers.GetCompilationFromSourceFilesAsync(files.Select(file => (file.Name, file.Content)));
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
            compilation = compilation.RemoveSyntaxTrees(compilation.SyntaxTrees.Where(tree =>
                !files.Any(file => file.Name == tree.FilePath))).WithReferences(references).AddSyntaxTrees(customization ?? []);
            var sourceGenerators = System.Reflection.Assembly.Load("System.ClientModel.SourceGeneration").GetTypes()
                .Where(type => type.IsDefined(typeof(GeneratorAttribute), inherit: false))
                .Select(type => Activator.CreateInstance(type))
                .Select(sourceGenerator => sourceGenerator is ISourceGenerator legacy
                    ? legacy : ((IIncrementalGenerator)sourceGenerator!).AsSourceGenerator());
            CSharpGeneratorDriver.Create(sourceGenerators).RunGeneratorsAndUpdateCompilation(compilation,
                out var generatedCompilation, out var diagnostics);
            Assert.IsEmpty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
            using var stream = new System.IO.MemoryStream();
            var emitted = generatedCompilation.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        }

        [TestCase(InputModelTypeUsage.Input, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Output, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Input | InputModelTypeUsage.Output, "WidgetContent")]
        public void RequestSuffixUsageIsReflectedInGeneratedCode(InputModelTypeUsage usage, string expectedName)
        {
            var input = InputFactory.Model("WidgetRequest",
                usage: usage | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("serviceRequest", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input]);
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(input)!;
            var code = new TypeProviderWriter(model).Write().Content;

            Assert.AreEqual(Helpers.GetExpectedFromFile(usage.ToString()).ReplaceLineEndings("\n"), code);
            Assert.AreEqual($"{expectedName}.cs", System.IO.Path.GetFileName(model.RelativeFilePath));
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
        }

        [TestCase("WidgetContent", "Sample.Models", true, "WidgetRequest", false)]
        [TestCase("WidgetContent", "Sample.Models", true, "WidgetRequest", true)]
        [TestCase("WidgetContent", "Other.Models", true, "WidgetContent", false)]
        [TestCase("WidgetContent", "Other.Models", true, "WidgetContent", true)]
        [TestCase("IpContent", "Sample.Models", false, "IPRequest", false)]
        [TestCase("IpContent", "Sample.Models", true, "IPContent", true)]
        public void ModelSuffixDoesNotCollideWithClient(
            string clientName, string clientNamespace, bool exactName, string expectedName, bool clientFirst)
        {
            var input = InputFactory.Model(clientName.StartsWith("Ip", StringComparison.Ordinal) ? "IpRequest" : "WidgetRequest",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputClient = InputFactory.Client(clientName, clientNamespace: clientNamespace, isExactName: exactName);
            MockHelpers.LoadMockGenerator(inputModels: () => [input], clients: () => [inputClient]);
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            ClientProvider? client = clientFirst ? factory.CreateClient(inputClient) : null;
            var model = factory.CreateModel(input)!;
            client ??= factory.CreateClient(inputClient)!;

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(client, factory.CSharpTypeMap[client.Type]);
            Assert.AreNotEqual(model.Type, client.Type);
        }

        [TestCase("GadgetClient", "WidgetResponse", "WidgetResponse", "WidgetResult")]
        [TestCase("WidgetContent", "WidgetRequest", "WidgetRequest", "CustomizedContent")]
        public async Task ModelSuffixDoesNotCollideWithCustomizedClient(
            string clientName, string modelName, string expectedName, string expectedClientName)
        {
            var input = InputFactory.Model(modelName, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputClient = InputFactory.Client(clientName, clientNamespace: "Sample.Models", isExactName: true);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [input],
                clients: () => [inputClient],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(input)!;
            var client = factory.CreateClient(inputClient)!;

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreEqual(expectedClientName, client.Name);
            Assert.IsNull(model.CustomCodeView);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(client, factory.CSharpTypeMap[client.Type]);
        }

        [Test]
        public void ModelSuffixFallbackDoesNotCollideWithClient()
        {
            var input = InputFactory.Model("WidgetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            MockHelpers.LoadMockGenerator(inputModels: () => [input], clients: () =>
            [
                InputFactory.Client("WidgetContent", clientNamespace: "Sample.Models", isExactName: true),
                InputFactory.Client("WidgetRequest", clientNamespace: "Sample.Models", isExactName: true)
            ]);

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;

            Assert.AreEqual("WidgetRequest1", model.Name);
        }

        [TestCase(false, "json")]
        [TestCase(true, "json")]
        [TestCase(false, "xml")]
        [TestCase(true, "xml")]
        [TestCase(false, "multipart")]
        [TestCase(true, "multipart")]
        [TestCase(false, "dynamic")]
        [TestCase(true, "dynamic")]
        [TestCase(true, "dynamic-array")]
        [TestCase(true, "additional")]
        [TestCase(false, "json", true)]
        [TestCase(true, "json", true)]
        [TestCase(false, "xml", true)]
        [TestCase(true, "xml", true)]
        [TestCase(false, "dynamic", true)]
        [TestCase(true, "dynamic", true)]
        [TestCase(false, "dynamic-derived")]
        [TestCase(true, "dynamic-derived")]
        [TestCase(false, "dynamic-derived", true)]
        [TestCase(true, "dynamic-derived", true)]
        public async Task ExperimentalPropertySuppressionsAreScoped(bool experimentalValueType, string format, bool isNullable = false)
        {
            var formatUsage = format switch
            {
                "xml" => InputModelTypeUsage.Xml,
                "multipart" => InputModelTypeUsage.MultipartFormData,
                _ => InputModelTypeUsage.Json
            };
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | formatUsage;
            var value = InputFactory.Experimental(InputFactory.Model("PreviewValue",
                usage: format == "multipart" ? InputModelTypeUsage.Json : usage,
                isDynamicModel: format.StartsWith("dynamic", StringComparison.Ordinal)), "TYPE001");
            InputType propertyType = format == "dynamic-array"
                ? InputFactory.Array(value)
                : experimentalValueType && format != "additional" ? value : InputPrimitiveType.String;
            if (isNullable)
            {
                propertyType = new InputNullableType(propertyType);
            }
            var property = InputFactory.Experimental(
                InputFactory.Property("preview", propertyType,
                    serializationOptions: InputFactory.Serialization.Options(
                        xml: InputFactory.Serialization.Xml("preview"),
                        multipart: InputFactory.Serialization.Multipart("preview", isFilePart: false, defaultContentTypes: ["application/json"]))),
                "PROPERTY001");
            var stableProperty = InputFactory.Property("stable", InputPrimitiveType.String,
                serializationOptions: InputFactory.Serialization.Options(xml: InputFactory.Serialization.Xml("stable")));
            var baseModel = format == "dynamic-derived"
                ? InputFactory.Model("BasePayload", properties: [property], usage: usage)
                : null;
            var input = InputFactory.Model("Payload",
                properties: baseModel is null ? [property, stableProperty] : [stableProperty],
                usage: usage,
                isDynamicModel: format.StartsWith("dynamic", StringComparison.Ordinal),
                additionalProperties: format == "additional" ? value : null,
                baseModel: baseModel);
            var inputModels = new List<InputModelType> { input };
            if (experimentalValueType)
            {
                inputModels.Add(value);
            }
            if (baseModel is not null)
            {
                inputModels.Add(baseModel);
            }
            MockHelpers.LoadMockGenerator(inputModels: () => inputModels);
            var generator = ScmCodeModelGenerator.Instance;
            var model = generator.TypeFactory.CreateModel(input)!;
            var serialization = model.SerializationProviders.Single(provider => format == "multipart"
                ? provider is MultipartFormDataSerializationDefinition : provider is MrwSerializationTypeDefinition);
            foreach (var provider in new[] { model, serialization })
            {
                Assert.IsFalse(provider.DisabledFileWarnings.Any(suppression =>
                    suppression.Code.ToDisplayString() == Snippet.Literal("PROPERTY001").ToDisplayString() ||
                    suppression.Code.ToDisplayString() == Snippet.Literal("TYPE001").ToDisplayString()));
            }
            var code = new TypeProviderWriter(serialization).Write().Content;
            var disable = code.IndexOf("#pragma warning disable PROPERTY001", StringComparison.Ordinal);
            var restore = code.IndexOf("#pragma warning restore PROPERTY001", StringComparison.Ordinal);
            var writeMethod = format switch { "xml" => "void XmlModelWriteCore(", "multipart" => "ToMultipartFormContent(", _ => "void JsonModelWriteCore(" };
            Assert.Greater(disable, code.IndexOf(writeMethod, StringComparison.Ordinal));
            Assert.Greater(restore, code.IndexOf("Preview", disable, StringComparison.Ordinal));
            Assert.Less(restore, code.IndexOf("Optional.IsDefined(Stable)", StringComparison.Ordinal));

            if (isNullable && format != "xml")
            {
                var propertyModel = baseModel is null ? model : generator.TypeFactory.CreateModel(baseModel)!;
                var presence = ScmModel.GetNullablePropertyPresence(propertyModel.Properties.Single(p => p.Name == "Preview"));
                Assert.That(presence, Is.Not.Null);
                StringAssert.Contains(presence!.Name, code[disable..restore]);
            }

            var providers = generator.OutputLibrary.TypeProviders
                .Where(provider => provider is not Utf8JsonBinaryContentDefinition and not BinaryContentHelperDefinition)
                .ToArray();
            var trees = providers.Concat(providers.SelectMany(provider => provider.SerializationProviders))
                .Select(provider => new TypeProviderWriter(provider).Write())
                .Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name));
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location)).ToArray();
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error);
            using var workspace = new AdhocWorkspace();
            var project = workspace.AddProject("ScopedExperimentalProperties", LanguageNames.CSharp)
                .WithCompilationOptions(options).AddMetadataReferences(references);
            foreach (var tree in trees.Append(CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile("Context"))))
            {
                project = project.AddDocument(tree.FilePath, tree.GetRoot().WithAdditionalAnnotations(Simplifier.Annotation)).Project;
            }
            var simplifiedTrees = new List<SyntaxTree>();
            foreach (var document in project.Documents)
            {
                var simplified = await Simplifier.ReduceAsync(document);
                simplifiedTrees.Add((await simplified.GetSyntaxTreeAsync())!);
            }
            var compilation = CSharpCompilation.Create("ScopedExperimentalProperties", simplifiedTrees, references, options);
            Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => $"{diagnostic} [{diagnostic.Location.SourceTree?.GetText().ToString(diagnostic.Location.SourceSpan)}]"));

            var consumer = CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile());
            var errors = compilation.AddSyntaxTrees(consumer).GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsTrue(errors.Any(diagnostic => diagnostic.Id == "PROPERTY001"));
            Assert.IsTrue(errors.All(diagnostic => diagnostic.Location.SourceTree == consumer));
        }

        [Test]
        public void ExperimentalModelAttributeIsNotRepeatedOnSerializationPartials()
        {
            var property = InputFactory.Experimental(InputFactory.Property("value", InputPrimitiveType.String), "PROPERTY001");
            var inputModel = InputFactory.Experimental(InputFactory.Model("Payload", properties: [property]), "MODEL001", "DEP001");
            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            Assert.AreEqual(1, model.Attributes.Count(a => a.Type.Equals(typeof(ExperimentalAttribute))));
            Assert.IsNotEmpty(model.SerializationProviders);
            foreach (var serialization in model.SerializationProviders)
            {
                Assert.IsFalse(serialization.Attributes.Any(a => a.Type.Equals(typeof(ExperimentalAttribute))));
                CollectionAssert.AreEqual(
                    new[] { "DEP001" }.Select(id => Snippet.Literal(id).ToDisplayString()),
                    serialization.DisabledFileWarnings.Select(s => s.Code.ToDisplayString()));
                StringAssert.DoesNotContain("#pragma warning disable MODEL001", new TypeProviderWriter(serialization).Write().Content);
            }
        }

        private sealed class DerivedScmModelProvider : ScmModel
        {
            public DerivedScmModelProvider(InputModelType inputModel) : base(inputModel)
            {
            }
        }

        [SetUp]
        public void SetUp()
        {
            MockHelpers.LoadMockGenerator();
        }

        [Test]
        public void CanBeInherited()
        {
            var provider = new DerivedScmModelProvider(InputFactory.Model("model"));

            Assert.IsInstanceOf<ScmModel>(provider);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullablePropertiesTrackPresenceWithoutChangingConstructorSignatures(bool isDynamic)
        {
            var inputModel = InputFactory.Model("model", isDynamicModel: isDynamic, properties:
            [
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String)),
                InputFactory.Property("number", new InputNullableType(InputPrimitiveType.Int32)),
                InputFactory.Property("child", new InputNullableType(InputFactory.Model("child"))),
                InputFactory.Property("optionalText", InputPrimitiveType.String),
                InputFactory.Property("requiredText", new InputNullableType(InputPrimitiveType.String), isRequired: true)
            ]);
            var model = new ScmModel(inputModel);

            foreach (var name in new[] { "Text", "Number", "Child" })
            {
                var property = model.Properties.Single(p => p.Name == name);
                Assert.That(property.Body, Is.InstanceOf<MethodPropertyBody>());
                Assert.That(property.BackingField, Is.Not.Null);
                Assert.That(property.BackingField!.Type, Is.EqualTo(property.Type));
                Assert.That(property.BackingField.WireInfo, Is.Null);
                Assert.That(property.Body.HasSetter, Is.True);
                Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Modifiers, Is.EqualTo(FieldModifiers.Private));
            }
            Assert.That(model.Properties.Single(p => p.Name == "OptionalText").Body, Is.InstanceOf<AutoPropertyBody>());
            Assert.That(model.Properties.Single(p => p.Name == "RequiredText").Body, Is.InstanceOf<AutoPropertyBody>());
            Assert.That(model.FullConstructor.Signature.Parameters.Count, Is.EqualTo(6));
            Assert.That(model.FullConstructor.Signature.Parameters.Take(5).Select(p => p.Type),
                Is.EqualTo(model.Properties.Where(p => p.WireInfo != null).Select(p => p.Type)));
            Assert.That(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                .Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "requiredText" }));
        }

        [Test]
        public void OptionalNullableOutputPropertyTracksPresenceWithoutAddingSetter()
        {
            var inputModel = InputFactory.Model("model", usage: InputModelTypeUsage.Output | InputModelTypeUsage.Json, properties:
            [
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String), isReadOnly: true)
            ]);
            var model = new ScmModel(inputModel);
            var property = model.Properties.Single();

            Assert.That(property.BackingField, Is.Not.Null);
            Assert.That(property.Body.HasSetter, Is.False);
            Assert.That(model.FullConstructor.Signature.Parameters.Count, Is.EqualTo(2));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Modifiers, Is.EqualTo(FieldModifiers.Private));
        }

        [Test]
        public void OptionalNullableInheritedPresenceIsPrivateProtected(
            [Values(false, true)] bool isDynamic,
            [Values(false, true)] bool overridesProperty,
            [Values(0, 1, 3)] int intermediateModelCount)
        {
            var baseModel = InputFactory.Model("baseModel", isDynamicModel: isDynamic, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var inputs = new List<InputModelType> { baseModel };
            var ancestor = baseModel;
            for (var index = 0; index < intermediateModelCount; index++)
            {
                ancestor = InputFactory.Model($"middleModel{index}", baseModel: ancestor, properties:
                    [InputFactory.Property($"middleText{index}", new InputNullableType(InputPrimitiveType.String))],
                    isDynamicModel: isDynamic);
                inputs.Add(ancestor);
            }
            var leafProperties = new List<InputModelProperty>
            {
                InputFactory.Property("leafText", new InputNullableType(InputPrimitiveType.String))
            };
            if (overridesProperty)
            {
                leafProperties.Add(InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String)));
            }
            var leafModel = InputFactory.Model("leafModel", baseModel: ancestor,
                properties: leafProperties, isDynamicModel: isDynamic);
            inputs.Add(leafModel);
            MockHelpers.LoadMockGenerator(inputModels: () => inputs);
            var generator = ScmCodeModelGenerator.Instance;
            var leaf = (ScmModel)generator.TypeFactory.CreateModel(leafModel)!;
            var models = inputs.Select(input => (ScmModel)generator.TypeFactory.CreateModel(input)!).ToArray();
            var inheritedPresence = models[..^1]
                .SelectMany(model => model.Fields.Where(field => field.Type.Equals(typeof(bool)))).ToArray();

            Assert.That(inheritedPresence, Has.Length.EqualTo(intermediateModelCount + 1));
            Assert.That(inheritedPresence.Select(field => field.Modifiers),
                Is.All.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            var leafPresence = ScmModel.GetNullablePropertyPresence(leaf.Properties.Single(property => property.Name == "LeafText"))!;
            Assert.That(leafPresence.Modifiers, Is.EqualTo(FieldModifiers.Private));
            var serialization = (MrwSerializationTypeDefinition)leaf.SerializationProviders.Single();
            var returnStatement = (ExpressionStatement)serialization.BuildDeserializationMethod().BodyStatements!.Last();
            var newInstance = (NewInstanceExpression)((KeywordExpression)returnStatement.Expression).Expression!;
            Assert.That(newInstance.InitExpression!.Values.Keys,
                Is.EquivalentTo(inheritedPresence.Append(leafPresence).Select(field => field.AsValueExpression)));
        }

        [Test]
        public void OptionalNullablePresenceIsPrivateProtectedForUnknownDiscriminatorVariant()
        {
            var input = InputFactory.Model("model", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))
            ]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input]);
            var generator = ScmCodeModelGenerator.Instance;
            var model = (ScmModel)generator.TypeFactory.CreateModel(input)!;
            var presence = ScmModel.GetNullablePropertyPresence(model.Properties.Single(property => property.Name == "Text"))!;

            Assert.That(input.DerivedModels, Is.Empty);
            Assert.That(presence.Modifiers, Is.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            var unknown = generator.TypeFactory.CreateModel(input.DiscriminatedSubtypes["unknown"])!;
            var serialization = (MrwSerializationTypeDefinition)unknown.SerializationProviders.Single();
            var returnStatement = (ExpressionStatement)serialization.BuildDeserializationMethod().BodyStatements!.Last();
            var newInstance = (NewInstanceExpression)((KeywordExpression)returnStatement.Expression).Expression!;
            Assert.That(newInstance.InitExpression!.Values.Keys, Does.Contain(presence.AsValueExpression));
        }

        [Test]
        public void OptionalNullableExtensibleEnumDiscriminatorPreservesInternalSetter()
        {
            var reasonEnum = InputFactory.StringEnum(
                "warningReason",
                [("quotaExceeded", "quotaExceeded")],
                isExtensible: true);
            var nullableReason = new InputNullableType(reasonEnum);
            var derivedModel = InputFactory.Model(
                "quotaWarning",
                discriminatedKind: "quotaExceeded",
                properties: [InputFactory.Property("reason", nullableReason, isRequired: false, isDiscriminator: true)]);
            var baseModelInput = InputFactory.Model(
                "discoveryWarning",
                properties: [InputFactory.Property("reason", nullableReason, isRequired: false, isDiscriminator: true)],
                discriminatedModels: new Dictionary<string, InputModelType> { { "quotaExceeded", derivedModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModelInput, derivedModel], inputEnums: () => [reasonEnum]);
            var baseModel = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(baseModelInput)!;

            var discriminator = baseModel.Properties.Single(p => p.Name == "Reason");
            Assert.That(discriminator.Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
            Assert.That(discriminator.Body, Is.InstanceOf<MethodPropertyBody>());
            var body = (MethodPropertyBody)discriminator.Body;
            Assert.That(body.HasSetter, Is.True);
            Assert.That(body.SetterModifiers, Is.EqualTo(MethodSignatureModifiers.Internal));

            var content = new TypeProviderWriter(baseModel).Write().Content;
            StringAssert.Contains("internal set", content);
        }

        [Test]
        public void OptionalNullablePresenceFieldsDoNotCollideWithOtherBackingFields()
        {
            var model = new ScmModel(InputFactory.Model("model", properties:
            [
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String)),
                InputFactory.Property("textIsDefined", new InputNullableType(InputPrimitiveType.String))
            ]));

            Assert.That(model.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.Properties.Select(p => p.BackingField!.Type), Is.All.EqualTo(model.Properties[0].Type));
            Assert.That(ScmModel.GetNullablePropertyPresence(model.Properties[0])!.Name, Is.EqualTo("_textIsDefined1"));
        }

        [Test]
        public void OptionalNullableFieldsPreserveDeclarationOrder(
            [Values(false, true)] bool isDynamic,
            [Values(0, 1, 128)] int propertyCount)
        {
            var model = new ScmModel(InputFactory.Model("model", isDynamicModel: isDynamic,
                additionalProperties: InputPrimitiveType.String,
                properties: Enumerable.Range(0, propertyCount)
                    .Select(i => InputFactory.Property($"text{i}", new InputNullableType(InputPrimitiveType.String))).ToArray()));
            var nullableProperties = model.Properties.Where(p => ScmModel.GetNullablePropertyPresence(p) is not null).ToArray();
            var expectedFields = nullableProperties
                .SelectMany(p => new[] { p.BackingField!, ScmModel.GetNullablePropertyPresence(p)! }).ToArray();
            var presenceFieldSet = expectedFields.ToHashSet();

            Assert.That(nullableProperties, Has.Length.EqualTo(propertyCount));
            Assert.That(model.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.Fields.Where(presenceFieldSet.Contains), Is.EqualTo(expectedFields));
            Assert.That(model.Fields, Does.Contain(model.Properties.Single(p => p.IsAdditionalProperties).BackingField));
            Assert.That(model.Fields.Count(f => f.Name.EndsWith("IsDefined", StringComparison.Ordinal)), Is.EqualTo(propertyCount));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullableBackingFieldsDoNotCollideWithAdditionalProperties(bool isDynamic)
        {
            var model = new ScmModel(InputFactory.Model("model", isDynamicModel: isDynamic,
                additionalProperties: InputPrimitiveType.String, properties:
                [
                    InputFactory.Property("additionalStringProperties", new InputNullableType(InputPrimitiveType.String)),
                    InputFactory.Property("additionalStringPropertiesIsDefined", new InputNullableType(InputPrimitiveType.String))
                ]));

            var property = model.Properties.Single(p => p.Name == "AdditionalStringProperties");
            Assert.That(property.BackingField!.Name, Is.EqualTo("_additionalStringProperties1"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo("_additionalStringPropertiesIsDefined1"));
            Assert.That(model.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.Fields, Does.Contain(property.BackingField));
            Assert.That(model.Properties.Single(p => p.IsAdditionalProperties).BackingField!.Type.IsDictionary, Is.True);
        }

        [Test]
        public async Task OptionalNullableFieldsDoNotHideInheritedCustomFields()
        {
            var baseModel = InputFactory.Model("baseModel");
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: middleModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [baseModel, middleModel, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var customFields = model.BaseModelProvider!.BaseModelProvider!.CustomCodeView!.Fields;

            Assert.That(customFields.Select(f => f.Name), Is.EquivalentTo(new[]
            {
                "_text", "_text1", "_text2", "_text4",
                "_textIsDefined", "_textIsDefined1", "_textIsDefined2", "_textIsDefined4"
            }));
            Assert.That(model.Fields.Select(f => f.Name).Intersect(customFields.Select(f => f.Name)), Is.Empty);
            var property = model.Properties.Single();
            Assert.That(property.BackingField!.Name, Is.EqualTo("_text3"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo("_textIsDefined3"));
        }

        [Test]
        public async Task OptionalNullableFieldsDoNotCollideWithCustomProperties()
        {
            var baseModel = InputFactory.Model("baseModel");
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("model", baseModel: middleModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var customCompilation = await Helpers.GetCompilationFromDirectoryAsync();
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [baseModel, middleModel, derivedModel],
                compilation: () => Task.FromResult(customCompilation));
            var generator = ScmCodeModelGenerator.Instance;
            var model = (ScmModel)generator.TypeFactory.CreateModel(derivedModel)!;
            var generatedTrees = new[] { baseModel, middleModel, derivedModel }
                .Select(input => generator.TypeFactory.CreateModel(input)!)
                .Select(provider => CSharpSyntaxTree.ParseText(new TypeProviderWriter(provider).Write().Content))
                .ToArray();
            var compilation = customCompilation.AddSyntaxTrees(generatedTrees);

            Assert.That(compilation.GetDiagnostics().Where(diagnostic =>
                diagnostic.Severity == DiagnosticSeverity.Error &&
                generatedTrees.Contains(diagnostic.Location.SourceTree)), Is.Empty);
            var property = model.Properties.Single();
            Assert.That(property.BackingField!.Name, Is.EqualTo("_text2"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo("_textIsDefined2"));
        }

        [TestCase("URL", "_url", "_urlIsDefined")]
        [TestCase("IPAddress", "_ipAddress", "_ipAddressIsDefined")]
        [TestCase("class", "_class", "_classIsDefined")]
        public void OptionalNullableFieldsUseVariableNames(string name, string backingName, string presenceName)
        {
            var model = new ScmModel(InputFactory.Model("model", properties:
                [InputFactory.Property(name, new InputNullableType(InputPrimitiveType.String))]));
            var property = model.Properties.Single();

            Assert.That(property.BackingField!.Name, Is.EqualTo(backingName));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo(presenceName));
        }

        [Test]
        public void OptionalNullableFieldsDoNotHideInheritedGeneratedProperties(
            [Values(0, 1, 3)] int intermediateModelCount,
            [Values(0, 1, 3)] int collisionCount)
        {
            var ancestorProperties = Enumerable.Range(0, collisionCount)
                .SelectMany(index =>
                {
                    var suffix = index == 0 ? "" : index.ToString();
                    return new[]
                    {
                        InputFactory.Property($"_text{suffix}", InputPrimitiveType.String, isExactName: true),
                        InputFactory.Property($"_textIsDefined{suffix}", InputPrimitiveType.String, isExactName: true)
                    };
                }).ToArray();
            var baseModel = InputFactory.Model("baseModel", properties: ancestorProperties);
            var inputs = new List<InputModelType> { baseModel };
            var ancestor = baseModel;
            for (var index = 0; index < intermediateModelCount; index++)
            {
                ancestor = InputFactory.Model($"middleModel{index}", baseModel: ancestor, properties: []);
                inputs.Add(ancestor);
            }
            var derivedModel = InputFactory.Model("derivedModel", baseModel: ancestor, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            inputs.Add(derivedModel);
            MockHelpers.LoadMockGenerator(inputModels: () => inputs);
            var generator = ScmCodeModelGenerator.Instance;
            var models = inputs.Select(input => generator.TypeFactory.CreateModel(input)!).ToArray();
            var trees = models.Select(provider =>
                CSharpSyntaxTree.ParseText(new TypeProviderWriter(provider).Write().Content)).ToArray();
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
            // Serialization partials, which read presence flags, are not included in this compilation.
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error)
                .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["CS0414"] = ReportDiagnostic.Suppress });
            var compilation = CSharpCompilation.Create("InheritedGeneratedPropertyCollisions", trees, references,
                options);

            Assert.That(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(models[0].CanonicalView.Properties.Select(property => property.Name),
                Is.EquivalentTo(ancestorProperties.Select(property => property.Name)));
            var property = models[^1].Properties.Single();
            var expectedSuffix = collisionCount == 0 ? "" : collisionCount.ToString();
            Assert.That(property.BackingField!.Name, Is.EqualTo($"_text{expectedSuffix}"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo($"_textIsDefined{expectedSuffix}"));
        }

        [Test]
        public void OptionalNullableReadonlyStructDoesNotAddMutableFields()
        {
            var model = new ScmModel(InputFactory.Model("model", modelAsStruct: true, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]));
            var property = model.Properties.Single();

            Assert.That(model.DeclarationModifiers.HasFlag(TypeSignatureModifiers.ReadOnly), Is.True);
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Null);
            Assert.That(property.BackingField, Is.Null);
            Assert.That(property.Body.HasSetter, Is.False);
            Assert.That(model.Fields.All(f => f.Modifiers.HasFlag(FieldModifiers.ReadOnly)), Is.True);
        }

        [Test]
        public void OptionalNullableBackingFieldDoesNotHideInheritedPresence()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: middleModel, properties:
                [InputFactory.Property("textIsDefined", new InputNullableType(InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, middleModel, derivedModel]);
            var provider = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = provider.BaseModelProvider!.BaseModelProvider!.Properties.Single();
            var property = provider.Properties.Single();

            Assert.That(property.BackingField!.Name, Is.Not.EqualTo(ScmModel.GetNullablePropertyPresence(baseProperty)!.Name));
            Assert.That(provider.Fields.Select(f => f.Name), Is.Unique);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullableOverrideSharesBasePresence(bool narrowed)
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(narrowed ? InputFactory.Literal.String("value") : InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, derivedModel]);
            var provider = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = provider.BaseModelProvider!.Properties.Single();
            var property = provider.Properties.Single();

            Assert.That(ScmModel.GetNullablePropertyPresence(property),
                Is.SameAs(ScmModel.GetNullablePropertyPresence(baseProperty)));
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Not.Null);
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Modifiers,
                Is.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            Assert.That(provider.Fields, Is.Empty);
            Assert.That(property.Body, Is.InstanceOf<MethodPropertyBody>());
        }

        [Test]
        public void OptionalNullableOverrideThroughIntermediateModelSharesBasePresence()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: middleModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, middleModel, derivedModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = model.BaseModelProvider!.BaseModelProvider!.CanonicalView.Properties.Single();
            var property = model.Properties.Single();

            Assert.That(property.Modifiers.HasFlag(MethodSignatureModifiers.Override), Is.True);
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Not.Null);
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.SameAs(ScmModel.GetNullablePropertyPresence(baseProperty)));
            Assert.That(model.Fields, Is.Empty);
        }

        [Test]
        public void OptionalNullableBasePreservesStorageUsedByRequiredDerivedProperty()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String), isRequired: true)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, derivedModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = model.BaseModelProvider!.Properties.Single();
            var property = model.Properties.Single();

            Assert.That(property.Modifiers.HasFlag(MethodSignatureModifiers.New), Is.True);
            Assert.That(property.BackingField, Is.Not.Null);
            Assert.That(baseProperty.BackingField!.Name, Is.EqualTo(property.BackingField!.Name));
            Assert.That(baseProperty.BackingField.Modifiers, Is.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            Assert.That(model.BaseModelProvider.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.BaseModelProvider.Fields.Count(f => f.Name == baseProperty.BackingField.Name), Is.EqualTo(1));
            Assert.That(model.BaseModelProvider.Fields, Does.Contain(ScmModel.GetNullablePropertyPresence(baseProperty)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullableNewPropertyHasOwnPresenceAndStorage(bool baseIsNullable)
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", baseIsNullable ? new InputNullableType(InputPrimitiveType.String) : InputPrimitiveType.String, isRequired: true)]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, derivedModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var property = model.Properties.Single();
            var presence = ScmModel.GetNullablePropertyPresence(property);

            Assert.That(property.Modifiers.HasFlag(MethodSignatureModifiers.New), Is.True);
            Assert.That(presence, Is.Not.Null);
            Assert.That(presence!.EnclosingType, Is.SameAs(model));
            Assert.That(presence.Modifiers, Is.EqualTo(FieldModifiers.Private));
            Assert.That(property.BackingField!.EnclosingType, Is.SameAs(model));
            Assert.That(model.Fields, Does.Contain(property.BackingField));
            Assert.That(model.Fields, Does.Contain(presence));
            var setter = (MethodPropertyBody)property.Body;
            Assert.That(setter.Setter!.OfType<ExpressionStatement>()
                .Select(s => s.Expression).OfType<AssignmentExpression>().Select(a => a.Variable),
                Is.EquivalentTo(new ValueExpression[] { property.BackingField, presence }));
            Assert.That(model.Constructors, Does.Contain(model.FullConstructor));
            Assert.That(model.FullConstructor.BodyStatements!.OfType<ExpressionStatement>()
                .Select(s => s.Expression).OfType<AssignmentExpression>().Select(a => a.Variable),
                Does.Contain(property.BackingField.AsValueExpression));
        }

        [Test]
        public async Task OptionalNullableOverrideOfCustomBaseRetainsHandwrittenBehavior()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [baseModel, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;

            Assert.That(model.BaseModelProvider!.CanonicalView.Properties.Single().EnclosingType,
                Is.SameAs(model.BaseModelProvider.CustomCodeView));
            Assert.That(model.Properties, Is.Empty);
            Assert.That(model.Fields, Is.Empty);
        }

        [Test]
        public async Task OptionalNullableCustomPropertyRetainsHandwrittenBehavior()
        {
            var inputModel = InputFactory.Model("model", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var property = model.CanonicalView.Properties.Single();

            Assert.That(property.Name, Is.EqualTo("RenamedText"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Null);
            Assert.That(model.Fields.Select(f => f.Name), Is.EqualTo(new[] { "_additionalBinaryDataProperties" }));
            Assert.That(model.FullConstructor.Signature.Parameters.First().Name, Is.EqualTo("renamedText"));
        }

        [Test]
        public void TestSimpleDynamicModel()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestSingleDiscriminatorDynamicModel(bool validateBase)
        {
            InputModelType catModel = InputFactory.Model("cat", discriminatedKind: "cat", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
            ],
                isDynamicModel: true);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, catModel]);
            var outputLibrary = ScmCodeModelGenerator.Instance.OutputLibrary;

            var baseModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Pet");
            Assert.IsNotNull(baseModelProvider);

            var catModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Cat");
            Assert.IsNotNull(catModelProvider);
            var model = validateBase
                ? baseModelProvider
                : catModelProvider;

            Assert.IsNotNull(model);

            Assert.IsTrue(model!.IsDynamicModel);

            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            var caseName = TestContext.CurrentContext.Test.Properties.Get("caseName");
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{caseName}{validateBase}"), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestNestedDiscriminatorDynamicModel(bool discriminatedTypeIsDynamicModel)
        {
            InputModelType tigerModel = InputFactory.Model(
                "tiger",
                discriminatedKind: "tiger",
                isDynamicModel: discriminatedTypeIsDynamicModel,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ]);
            InputModelType catModel = InputFactory.Model(
                "cat",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "tiger", tigerModel } });
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, catModel, tigerModel]);
            var outputLibrary = ScmCodeModelGenerator.Instance.OutputLibrary;

            var model = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Tiger");
            Assert.IsNotNull(model);
            Assert.AreEqual(discriminatedTypeIsDynamicModel, model!.IsDynamicModel);

            if (discriminatedTypeIsDynamicModel)
            {
                AssertJsonIgnoreAttributeOnPatchProperty(model);
            }

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            var caseName = TestContext.CurrentContext.Test.Properties.Get("caseName");
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{caseName}{discriminatedTypeIsDynamicModel}"), file.Content);
        }

        [Test]
        public void TestDynamicModelWithBinaryDataAdditionalProps()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                additionalProperties: InputPrimitiveType.Any,
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            // Dynamic models with Record<unknown> (BinaryData additional properties) should generate
            // JsonPatch instead of AdditionalProperties.
            Assert.IsNotNull(model.JsonPatchProperty, "Dynamic models with Record<unknown> should generate JsonPatch");
            Assert.IsFalse(model.Properties.Any(p => p.IsAdditionalProperties),
                "Dynamic models with Record<unknown> should not generate AdditionalProperties");
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestDynamicModelWithBinaryDataAdditionalPropsBackCompat()
        {
            // Scenario: A model was previously shipped with AdditionalProperties (IDictionary<string, BinaryData>)
            // but the model has now been updated to use @dynamicModel. Both JsonPatch and AdditionalProperties
            // should be generated to maintain backward compatibility.
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                additionalProperties: InputPrimitiveType.Any,
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            // Backcompat: both JsonPatch and AdditionalProperties should be generated
            Assert.IsNotNull(model.JsonPatchProperty, "Dynamic model should generate JsonPatch");
            Assert.IsTrue(model.Properties.Any(p => p.IsAdditionalProperties),
                "Dynamic model should still generate AdditionalProperties for backcompat");
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_ParameterlessConstructorRestoredRemovesMockingConstructor()
        {
            // The last contract published a parameterless `protected BaseModel()`. The current generation
            // makes the discriminator required, so the abstract base's initialization constructor now takes a
            // parameter and the parameterless constructor is dropped. It is restored, and the generated
            // parameterless mocking constructor on the serialization partial is removed to avoid a duplicate.
            var derivedInputModel = InputFactory.Model(
                "derivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ]);
            var inputModel = InputFactory.Model(
                "baseModel",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "BaseModel");

            model.ProcessTypeForBackCompatibility();

            // The model gains the restored standalone parameterless constructor.
            var modelContent = new TypeProviderWriter(model).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile("Model"), modelContent);

            // The serialization partial no longer carries the parameterless mocking constructor (avoids CS0111).
            var serializationContent = new TypeProviderWriter(model.SerializationProviders.Single()).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile("Serialization"), serializationContent);
        }

        [Test]
        public async Task BackCompat_AccessibleParameterlessSerializationConstructorIsPreserved()
        {
            var inputModel = InputFactory.Model(
                "mockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "MockInputModel");
            var serializationProvider = model.SerializationProviders.Single();
            var serializationConstructor = serializationProvider.Constructors
                .Single(c => c.Signature.Parameters.Count == 0);
            var originalSignature = serializationConstructor.Signature;
            ValueExpression[] fullConstructorArguments =
                [.. model.FullConstructor.Signature.Parameters.Select(_ => Snippet.Default)];
            var fullConstructorInitializer = new ConstructorInitializer(
                IsBase: false,
                fullConstructorArguments);

            // Simulate a visitor making the serialization constructor public and routing it through
            // the full constructor.
            serializationConstructor.Update(
                signature: new ConstructorSignature(
                    originalSignature.Type,
                    originalSignature.Description,
                    MethodSignatureModifiers.Public,
                    originalSignature.Parameters,
                    originalSignature.Attributes,
                    fullConstructorInitializer));

            model.ProcessTypeForBackCompatibility();

            Assert.IsFalse(model.Constructors.Any(c => c.Signature.Parameters.Count == 0),
                "An accessible parameterless constructor already exists on the serialization partial.");
            var preservedConstructor = serializationProvider.Constructors
                .Single(c => c.Signature.Parameters.Count == 0);
            Assert.AreSame(serializationConstructor, preservedConstructor);
            Assert.AreSame(fullConstructorInitializer, preservedConstructor.Signature.Initializer);
        }

        [Test]
        public async Task BackCompat_InaccessibleParameterlessSerializationConstructorIsReplaced()
        {
            var inputModel = InputFactory.Model(
                "mockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_AccessibleParameterlessSerializationConstructorIsPreserved)),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "MockInputModel");
            var serializationProvider = model.SerializationProviders.Single();
            Assert.IsTrue(serializationProvider.Constructors.Any(c =>
                c.Signature.Parameters.Count == 0
                && c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal)));

            model.ProcessTypeForBackCompatibility();

            Assert.IsFalse(serializationProvider.Constructors.Any(c => c.Signature.Parameters.Count == 0));
            Assert.IsTrue(model.Constructors.Any(c =>
                c.Signature.Parameters.Count == 0
                && c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)));
        }

        [Test]
        public async Task BackCompat_StructParameterlessConstructorNotMovedFromSerialization()
        {
            // A struct always exposes a public parameterless constructor via its serialization (mocking)
            // constructor, so the last contract's parameterless constructor is already present. It must not
            // be moved onto the model partial, which would be pointless churn with no public API change.
            var inputModel = InputFactory.Model(
                "structModel",
                modelAsStruct: true,
                properties:
                [
                    InputFactory.Property("prop", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "StructModel");

            model.ProcessTypeForBackCompatibility();

            Assert.IsFalse(model.Constructors.Any(c => c.Signature.Parameters.Count == 0),
                "Struct model must not gain a parameterless constructor on the model partial.");
            Assert.IsTrue(model.SerializationProviders.Single().Constructors.Any(c => c.Signature.Parameters.Count == 0),
                "Struct serialization partial must retain its parameterless constructor.");
        }

        [Test]
        public void TestDynamicModelWithUnionAdditionalProps()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                additionalProperties: new InputUnionType("union", [InputPrimitiveType.String, InputPrimitiveType.Float64]),
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDynamicModelWithPropagators()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("p1",
                        InputFactory.Model(
                            "anotherDynamic",
                            isDynamicModel: true,
                            properties:
                            [
                                InputFactory.Property("a1", InputPrimitiveType.String, isRequired: true)
                            ]))
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDiscriminatedDynamicBaseModel()
        {
            var catModel = InputFactory.Model("cat", discriminatedKind: "cat", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var dogModel = InputFactory.Model("dog", discriminatedKind: "dog", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("barks", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel }, { "dog", dogModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, dogModel, catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(baseModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDiscriminatedDynamicDerivedModel()
        {
            var catModel = InputFactory.Model("cat", discriminatedKind: "cat", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var dogModel = InputFactory.Model("dog", discriminatedKind: "dog", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("barks", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel }, { "dog", dogModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, dogModel, catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDynamicDerivedModel()
        {
            var catModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ], isDynamicModel: true);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                derivedModels: [catModel]);

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestStructDynamicModel()
        {
            var catModel = InputFactory.Model("cat", isDynamicModel: true, modelAsStruct: true, properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestCustomStructDynamicModel()
        {
            var catModel = InputFactory.Model("cat", isDynamicModel: true, properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestDynamicModelWithCustomFullConstructor()
        {
            var catModel = InputFactory.Model("cat", isDynamicModel: true, properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var customCtor = model.CustomCodeView?.Constructors.FirstOrDefault(c => c.Signature.Parameters.Count > 0);
            Assert.IsNotNull(customCtor);

            var patchParam = customCtor!.Signature.Parameters.FirstOrDefault(p => p.Name == "patch");
            Assert.IsNotNull(patchParam);
            Assert.IsTrue(patchParam!.IsIn);
        }

        [Test]
        public void TestDynamicModelInheritsFromNonDiscriminatedBase()
        {
            var baseModel = InputFactory.Model(
                "animal",
                isDynamicModel: false,
                properties:
                [
                    InputFactory.Property("species", InputPrimitiveType.String, isRequired: true)
                ]);

            var dynamicDerivedModel = InputFactory.Model(
                "dog",
                isDynamicModel: true,
                baseModel: baseModel,
                properties:
                [
                    InputFactory.Property("barks", InputPrimitiveType.Boolean, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, dynamicDerivedModel]);
            var outputLibrary = ScmCodeModelGenerator.Instance.OutputLibrary;

            // Verify that the base model is NOT marked as dynamic
            var baseModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Animal");
            Assert.IsNotNull(baseModelProvider);
            Assert.IsFalse(baseModelProvider!.IsDynamicModel, "Non-discriminated base model should NOT be marked as dynamic");

            // Verify that the derived model IS marked as dynamic
            var derivedModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Dog");
            Assert.IsNotNull(derivedModelProvider);
            Assert.IsTrue(derivedModelProvider!.IsDynamicModel, "Derived model should be marked as dynamic");

            AssertJsonIgnoreAttributeOnPatchProperty(derivedModelProvider);

            var writer = new TypeProviderWriter(derivedModelProvider);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        private void AssertJsonIgnoreAttributeOnPatchProperty(ScmModel model)
        {
            var patchProperty = model.JsonPatchProperty;

            // JsonPatch property may be null if:
            // 1. The model only has additional properties without full dynamic model support
            // 2. The model inherits the property from a base class
            if (patchProperty == null)
            {
                return;
            }

            var jsonIgnoreAttribute = patchProperty.Attributes.FirstOrDefault(a => a.Type.Equals(typeof(JsonIgnoreAttribute)));
            Assert.IsNotNull(jsonIgnoreAttribute, "JsonPatch property should have JsonIgnore attribute");
        }

        [Test]
        public void TestMultipartFormDataModel_SingleRequiredFile()
        {
            var inputModel = MultipartModel(
                "MultiPartRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_MultiFileOnly()
        {
            var inputModel = MultipartModel(
                "BinaryArrayPartsRequest",
                [MultiFilePartProperty("pictures")]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_OptionalFile()
        {
            var inputModel = MultipartModel(
                "OptionalFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("optionalFile", isRequired: false),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_MultipleFiles()
        {
            var inputModel = MultipartModel(
                "DualFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("primaryFile"),
                    FilePartProperty("secondaryFile", isRequired: false),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_WithRequiredFilename_EmitsAugmentedOverloads()
        {
            // Required filename triggers the string/Stream/BinaryData augmented overloads.
            var filename = InputFactory.Property("filename", InputPrimitiveType.String, isRequired: true);
            var inputModel = MultipartModel(
                "FileNamedRequest",
                [FilePartProperty("file", filename: filename)]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_MixedJsonAndMultipartUsage()
        {
            var inputModel = MultipartModel(
                "MixedUsageRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json | InputModelTypeUsage.MultipartFormData);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestModelWithOptionalFile_DoesNotGenerateDuplicateConstructors()
        {
            var inputModel = MultipartModel(
                "MixedOptionalFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage", isRequired: false),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json | InputModelTypeUsage.MultipartFormData);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            AssertNoDuplicateConstructors(model);
        }

        [Test]
        public void TestMultipartFormDataModel_OptionalFile_DoesNotGenerateDuplicateConstructors()
        {
            var inputModel = MultipartModel(
                "OptionalFileOnlyRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("optionalFile", isRequired: false),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            AssertNoDuplicateConstructors(model);
        }

        [TestCase("Stream")]
        [TestCase("BinaryData")]
        public async Task TestMultipartFormDataModel_CustomizedFileType_DoesNotGenerateFileConstructors(string customType)
        {
            var inputModel = MultipartModel(
                "CustomizedFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(customType));

            var model = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ScmModel>().Single(t => t.Name == "CustomizedFileRequest");
            var file = new TypeProviderWriter(model).Write();

            Assert.IsFalse(
                file.Content.Contains("FileBinaryContent"),
                $"Customized file property should not produce FileBinaryContent constructors.\n{file.Content}");
        }

        [Test]
        public async Task TestMultipartFormDataModel_LastContractFileType_KeepsFileBinaryContentFrameworkType()
        {
            // The last contract already ships `public FileBinaryContent ProfileImage { get; }`. The
            // back-compat property type preservation must recognize the symbol-backed
            // `System.ClientModel.FileBinaryContent` as the same type as the generated framework type,
            // otherwise the model loses its convenience constructors and [Experimental] attributes.
            var inputModel = MultipartModel(
                "MultiPartRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var model = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ScmModel>().Single(t => t.Name == "MultiPartRequest");

            var profileImage = model.Properties.Single(p => p.Name == "ProfileImage");
            Assert.IsTrue(profileImage.Type.IsFrameworkType, "The file property must remain the FileBinaryContent framework type.");
            Assert.IsTrue(ScmModel.IsFileBinaryContentType(profileImage.Type));

            var file = new TypeProviderWriter(model).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestFileBinaryContentConstructor_WithoutMultipartUsage_HasExperimentalAttribute()
        {
            var inputModel = MultipartModel(
                "PluginMultipartRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            var fileConstructors = model.Constructors
                .Where(c => c.Signature.Parameters.Any(p => ScmModel.IsFileBinaryContentType(p.Type)))
                .ToList();
            Assert.IsNotEmpty(fileConstructors, "Expected a constructor taking a FileBinaryContent parameter.");

            foreach (var constructor in fileConstructors)
            {
                if (constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal))
                {
                    Assert.IsNotEmpty(
                        constructor.Suppressions,
                        "Internal constructor with FileBinaryContent parameter should suppress the experimental diagnostic.");
                }
                else
                {
                    Assert.IsTrue(
                        constructor.Signature.Attributes.Any(a => a.Type.Equals(typeof(ExperimentalAttribute))),
                        "Public constructor with FileBinaryContent parameter should have the experimental attribute.");
                }
            }
        }

        private static void AssertNoDuplicateConstructors(ScmModel model)
        {
            var signatures = model.Constructors
                .Select(c => $"{c.Signature.Modifiers}({string.Join(",", c.Signature.Parameters.Select(p => p.Type.ToString()))})")
                .ToList();
            var duplicates = signatures
                .GroupBy(s => s)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            Assert.IsEmpty(
                duplicates,
                $"Model '{model.Name}' has duplicate constructor signatures: {string.Join(", ", duplicates)}.\nAll signatures: {string.Join("; ", signatures)}");
        }

        private static InputModelProperty FilePartProperty(string name, bool isRequired = true, InputModelProperty? filename = null)
            => InputFactory.Property(
                name,
                InputFactory.FileType(),
                isRequired: isRequired,
                serializationOptions: InputFactory.Serialization.Options(
                    multipart: InputFactory.Serialization.Multipart(name, isFilePart: true, filename: filename)));

        private static InputModelProperty MultiFilePartProperty(string name)
            => InputFactory.Property(
                name,
                InputFactory.Array(InputFactory.FileType()),
                isRequired: true,
                serializationOptions: InputFactory.Serialization.Options(
                    multipart: InputFactory.Serialization.Multipart(name, isFilePart: true, isMulti: true)));

        private static InputModelProperty NonFilePartProperty(string name, InputType type)
            => InputFactory.Property(
                name,
                type,
                isRequired: true,
                serializationOptions: InputFactory.Serialization.Options(
                    multipart: InputFactory.Serialization.Multipart(name, isFilePart: false, defaultContentTypes: ["text/plain"])));

        private static InputModelType MultipartModel(
            string name,
            IEnumerable<InputModelProperty> properties,
            InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.MultipartFormData)
            => InputFactory.Model(name, usage: usage, properties: properties);

    }
}
