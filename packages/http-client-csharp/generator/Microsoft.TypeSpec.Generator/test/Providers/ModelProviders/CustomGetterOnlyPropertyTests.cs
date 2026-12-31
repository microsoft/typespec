// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Providers.ModelProviders
{
    public class CustomGetterOnlyPropertyTests
    {
        [TestCase("public string OrganizationName => Name;")]
        [TestCase("public string OrganizationName { get => Name; }")]
        [TestCase("public string OrganizationName { get { return Name; } }")]
        [TestCase("private string _org; public ref readonly string OrganizationName => ref _org;")]
        public async Task CustomNonAutoGetterOnlyProperty_ExcludedFromConstructorsAndModelFactory(string propertyDeclaration)
        {
            var inputModel = InputFactory.Model(
                "OrganizationData",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isReadOnly: true),
                    InputFactory.Property("organizationName", InputPrimitiveType.String, isReadOnly: true, isHttpMetadata: true, serializedName: "name"),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var customSource = $$"""
                namespace Sample.Models
                {
                    public partial class OrganizationData
                    {
                        {{propertyDeclaration}}
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("OrganizationData.cs", customSource)]));

            var model = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "OrganizationData");
            var generatedModel = new TypeProviderWriter(model).Write().Content;
            var fullCtorParams = model.FullConstructor.Signature.Parameters.Select(p => p.Name).ToArray();

            Assert.That(model.CustomCodeView!.Properties.Single(p => p.Name == "OrganizationName").Body, Is.TypeOf<MethodPropertyBody>());
            Assert.That(fullCtorParams, Does.Not.Contain("organizationName"));
            Assert.That(generatedModel, Does.Not.Contain("OrganizationName = organizationName"));
            Assert.That(generatedModel, Does.Not.Contain("<param name=\"organizationName\">"));

            var modelFactory = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var factoryMethod = modelFactory.Methods.Single(m => m.Signature.Name == "OrganizationData");
            Assert.That(factoryMethod.Signature.Parameters.Select(p => p.Name), Does.Not.Contain("organizationName"));
        }

        [TestCase("public string OrganizationName { get; }")]
        [TestCase("public string OrganizationName { get; init; }")]
        [TestCase("public string OrganizationName { get; set; }")]
        [TestCase("private string _org; public string OrganizationName { get => _org; set => _org = value; }")]
        [TestCase("private string _org; public ref string OrganizationName => ref _org;")]
        public async Task CustomAssignableProperty_RetainedInFullConstructor(string propertyDeclaration)
        {
            var inputModel = InputFactory.Model(
                "OrganizationData",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isReadOnly: true),
                    InputFactory.Property("organizationName", InputPrimitiveType.String, isReadOnly: true, isHttpMetadata: true, serializedName: "name"),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var customSource = $$"""
                namespace Sample.Models
                {
                    public partial class OrganizationData
                    {
                        {{propertyDeclaration}}
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [inputModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("OrganizationData.cs", customSource)]));

            var model = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "OrganizationData");
            var generatedModel = new TypeProviderWriter(model).Write().Content;
            var fullCtorParams = model.FullConstructor.Signature.Parameters.Select(p => p.Name).ToArray();

            Assert.That(fullCtorParams, Does.Contain("organizationName"));
            Assert.That(generatedModel, Does.Contain("OrganizationName = organizationName;"));
        }

        [Test]
        public async Task DerivedModel_ExcludesBaseCustomComputedGetterFromConstructorsAndBaseInitializer()
        {
            var baseModel = InputFactory.Model(
                "BaseItem",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("aliasName", InputPrimitiveType.String, isRequired: true),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var derivedModel = InputFactory.Model(
                "DerivedItem",
                properties:
                [
                    InputFactory.Property("extra", InputPrimitiveType.String, isRequired: true),
                ],
                baseModel: baseModel,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class BaseItem
                    {
                        public string AliasName => Name;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, derivedModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("BaseItem.cs", customSource)]));

            var baseProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "BaseItem");
            var derivedProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "DerivedItem");

            var baseCode = new TypeProviderWriter(baseProvider).Write().Content;
            var derivedCode = new TypeProviderWriter(derivedProvider).Write().Content;

            Assert.That(baseCode, Does.Not.Contain("aliasName"));
            Assert.That(baseCode, Does.Not.Contain("AliasName ="));
            Assert.That(derivedCode, Does.Not.Contain("aliasName"));
        }

        [Test]
        public async Task DiscriminatedBaseWithComputedGetterDiscriminator_OmitsLiteralFromDerivedBaseInitializer()
        {
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isDiscriminator: true, isRequired: true);
            var derivedModel = InputFactory.Model(
                "DerivedPolyDevice",
                properties:
                [
                    InputFactory.Property("extra", InputPrimitiveType.String),
                ],
                discriminatedKind: "TypeA",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var baseModel = new InputModelType(
                "BasePolyDevice",
                "Sample.Models",
                "Sample.Models.BasePolyDevice",
                "public",
                null,
                null,
                "Base discriminated device",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [discriminator],
                null,
                [],
                null,
                discriminator,
                new Dictionary<string, InputModelType> { ["TypeA"] = derivedModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class BasePolyDevice
                    {
                        public string Kind => "TypeA";
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, derivedModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("BasePolyDevice.cs", customSource)]));

            var baseProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "BasePolyDevice");
            var derivedProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "DerivedPolyDevice");

            var baseCode = new TypeProviderWriter(baseProvider).Write().Content;
            var derivedCode = new TypeProviderWriter(derivedProvider).Write().Content;

            Assert.That(baseCode, Does.Not.Contain("Kind = kind"));
            Assert.That(derivedCode, Does.Not.Contain(": base(\"TypeA\")"));
        }

        [Test]
        public async Task ShadowingCustomGetterOnlyProperty_RetainsBaseConstructorParameter()
        {
            var baseModel = InputFactory.Model(
                "BaseResource",
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isReadOnly: true),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var derivedModel = InputFactory.Model(
                "DerivedResource",
                properties:
                [
                    InputFactory.Property("extra", InputPrimitiveType.String),
                ],
                baseModel: baseModel,
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class DerivedResource
                    {
                        public new string Name => base.Name;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, derivedModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("DerivedResource.cs", customSource)]));

            var derivedProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "DerivedResource");
            var derivedCode = new TypeProviderWriter(derivedProvider).Write().Content;

            Assert.That(derivedProvider.FullConstructor.Signature.Parameters.Select(p => p.Name), Does.Contain("name"));
            Assert.That(derivedCode, Does.Contain(": base(name, additionalBinaryDataProperties)"));
        }

        [Test]
        public async Task ThreeLevelDiscriminatedHierarchyWithComputedRootDiscriminator_OmitsDuplicateIntermediateConstructor()
        {
            var leafDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var leafModel = InputFactory.Model(
                "DomesticCat",
                discriminatedKind: "domestic",
                properties:
                [
                    leafDiscriminator,
                    InputFactory.Property("breed", InputPrimitiveType.String, isRequired: true),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var midDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var midModel = new InputModelType(
                "Cat",
                "Sample.Models",
                "Sample.Models.Cat",
                "public",
                null,
                null,
                "Cat",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [midDiscriminator, InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)],
                null,
                [],
                "cat",
                midDiscriminator,
                new Dictionary<string, InputModelType> { ["domestic"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var rootModel = new InputModelType(
                "Pet",
                "Sample.Models",
                "Sample.Models.Pet",
                "public",
                null,
                null,
                "Pet",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [rootDiscriminator, InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)],
                null,
                [],
                null,
                rootDiscriminator,
                new Dictionary<string, InputModelType> { ["cat"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public abstract partial class Pet
                    {
                        public string Kind => "pet";
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("Pet.cs", customSource)]));

            var catProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "Cat");
            var signatures = catProvider.Constructors
                .Select(c => string.Join(",", c.Signature.Parameters.Select(p => p.Type.Name)))
                .ToArray();

            Assert.That(signatures.Distinct().Count(), Is.EqualTo(signatures.Length),
                $"Duplicate constructor signatures found on Cat: [{string.Join(" | ", signatures)}]");
        }

        [Test]
        public async Task IntermediateShadowingComputedDiscriminator_PreservesLeafDiscriminatorForwarding()
        {
            var leafDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var leafModel = InputFactory.Model(
                "DomesticCat",
                discriminatedKind: "domestic",
                properties:
                [
                    leafDiscriminator,
                    InputFactory.Property("breed", InputPrimitiveType.String, isRequired: true),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var midDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var midModel = new InputModelType(
                "Cat",
                "Sample.Models",
                "Sample.Models.Cat",
                "public",
                null,
                null,
                "Cat",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [midDiscriminator, InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)],
                null,
                [],
                "cat",
                midDiscriminator,
                new Dictionary<string, InputModelType> { ["domestic"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var rootModel = new InputModelType(
                "Pet",
                "Sample.Models",
                "Sample.Models.Pet",
                "public",
                null,
                null,
                "Pet",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [rootDiscriminator, InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)],
                null,
                [],
                null,
                rootDiscriminator,
                new Dictionary<string, InputModelType> { ["cat"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class Cat
                    {
                        public new string Kind => base.Kind;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("Cat.cs", customSource)]));

            var domesticCatProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "DomesticCat");
            var publicCtor = domesticCatProvider.Constructors.Single(c => c.Signature.Modifiers == MethodSignatureModifiers.Public);

            Assert.That(publicCtor.Signature.Initializer, Is.Not.Null);
            Assert.That(publicCtor.Signature.Initializer!.Arguments[0].ToDisplayString(), Is.EqualTo("\"domestic\""));
        }

        [Test]
        public async Task OptionalBaseDiscriminatorShadowedByDerivedComputedGetter_AssignsBaseExplicitly()
        {
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var derivedModel = InputFactory.Model(
                "DerivedOptionalDevice",
                properties:
                [
                    InputFactory.Property("extra", InputPrimitiveType.String),
                ],
                discriminatedKind: "TypeA",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var baseModel = new InputModelType(
                "BaseOptionalDevice",
                "Sample.Models",
                "Sample.Models.BaseOptionalDevice",
                "public",
                null,
                null,
                "Base device with optional discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [discriminator],
                null,
                [],
                null,
                discriminator,
                new Dictionary<string, InputModelType> { ["TypeA"] = derivedModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class DerivedOptionalDevice
                    {
                        public new string Kind => base.Kind;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, derivedModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("DerivedOptionalDevice.cs", customSource)]));

            var derivedProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "DerivedOptionalDevice");
            var derivedCode = new TypeProviderWriter(derivedProvider).Write().Content;

            Assert.That(derivedCode, Does.Contain("base.Kind = \"TypeA\";"));
        }

        [Test]
        public async Task DistinctWireNameComputedIntermediateDiscriminator_DoesNotOverwriteRootDiscriminator()
        {
            var leafModel = InputFactory.Model(
                "CatWithDistinctDiscriminator",
                properties:
                [
                    InputFactory.Property("breed", InputPrimitiveType.String),
                ],
                discriminatedKind: "cat",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var subkindDiscriminator = InputFactory.Property("subkind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var midModel = new InputModelType(
                "PetWithSubkind",
                "Sample.Models",
                "Sample.Models.PetWithSubkind",
                "public",
                null,
                null,
                "Intermediate pet with distinct subkind discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [subkindDiscriminator],
                null,
                [],
                "pet",
                subkindDiscriminator,
                new Dictionary<string, InputModelType> { ["cat"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var rootModel = new InputModelType(
                "AnimalWithKind",
                "Sample.Models",
                "Sample.Models.AnimalWithKind",
                "public",
                null,
                null,
                "Root animal with optional kind discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [rootDiscriminator],
                null,
                [],
                null,
                rootDiscriminator,
                new Dictionary<string, InputModelType> { ["pet"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class PetWithSubkind
                    {
                        public string Subkind => "cat";
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("PetWithSubkind.cs", customSource)]));

            var catProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "CatWithDistinctDiscriminator");
            var catCode = new TypeProviderWriter(catProvider).Write().Content;

            Assert.That(catCode, Does.Not.Contain("Kind = \"cat\""),
                $"Leaf constructor must not overwrite root 'Kind' with subkind value 'cat':\n{catCode}");
        }

        [Test]
        public async Task IntermediateShadowingComputedDiscriminatorWithProtectedRootSetter_InitializesViaBaseConstructor()
        {
            var leafModel = InputFactory.Model(
                "LeafProtectedDisc",
                properties:
                [
                    InputFactory.Property("breed", InputPrimitiveType.String),
                ],
                discriminatedKind: "leaf",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var midModel = new InputModelType(
                "MidProtectedDisc",
                "Sample.Models",
                "Sample.Models.MidProtectedDisc",
                "public",
                null,
                null,
                "Intermediate model shadowing root discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [
                    InputFactory.Property("meows", InputPrimitiveType.Boolean),
                    InputFactory.Property("region", InputPrimitiveType.String),
                    InputFactory.Property("count", InputPrimitiveType.Int32),
                ],
                null,
                [],
                "mid",
                null,
                new Dictionary<string, InputModelType> { ["leaf"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var rootModel = new InputModelType(
                "RootProtectedDisc",
                "Sample.Models",
                "Sample.Models.RootProtectedDisc",
                "public",
                null,
                null,
                "Root model with optional protected-setter discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [rootDiscriminator],
                null,
                [],
                null,
                rootDiscriminator,
                new Dictionary<string, InputModelType> { ["mid"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class RootProtectedDisc
                    {
                        public string Kind { get; protected set; }
                    }

                    public partial class MidProtectedDisc
                    {
                        public new string Kind => base.Kind;
                        public string Region { get; set; } = "west";
                        public int Count { get; set; } = GetDefaultCount();
                        private static int GetDefaultCount() => 42;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("ProtectedDisc.cs", customSource)]));

            var midProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MidProtectedDisc");
            var midCode = new TypeProviderWriter(midProvider).Write().Content;
            var leafProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "LeafProtectedDisc");
            var leafCode = new TypeProviderWriter(leafProvider).Write().Content;

            Assert.That(midCode, Does.Contain("private protected MidProtectedDisc(string kind)"));
            Assert.That(midCode, Does.Contain("base.Kind = kind;"));
            Assert.That(leafCode, Does.Not.Contain("((global::Sample.Models.RootProtectedDisc)this).Kind"),
                $"Leaf must not emit CS1540 cast assignment:\n{leafCode}");
            Assert.That(leafCode, Does.Contain("public LeafProtectedDisc() : base(\"leaf\")"),
                $"Leaf should call the discriminator-forwarding base constructor without touching optional properties:\n{leafCode}");
            Assert.That(leafCode, Does.Not.Contain("GetDefaultCount"),
                $"Leaf must not stringify non-constant property initializers:\n{leafCode}");
        }

        [Test]
        public async Task OptionalBaseDiscriminatorWithWritableOverride_PreservesUnqualifiedAssignment()
        {
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var derivedModel = InputFactory.Model(
                "DerivedWritableOverride",
                properties:
                [
                    InputFactory.Property("extra", InputPrimitiveType.String),
                ],
                discriminatedKind: "TypeA",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var baseModel = new InputModelType(
                "BaseVirtualDevice",
                "Sample.Models",
                "Sample.Models.BaseVirtualDevice",
                "public",
                null,
                null,
                "Base device with virtual optional discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [discriminator],
                null,
                [],
                null,
                discriminator,
                new Dictionary<string, InputModelType> { ["TypeA"] = derivedModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class BaseVirtualDevice
                    {
                        public virtual string Kind { get; set; }
                    }

                    public partial class DerivedWritableOverride
                    {
                        public override string Kind { get; set; }
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [baseModel, derivedModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("VirtualOverride.cs", customSource)]));

            var derivedProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "DerivedWritableOverride");
            var derivedCode = new TypeProviderWriter(derivedProvider).Write().Content;

            Assert.That(derivedCode, Does.Contain("Kind = \"TypeA\";"));
            Assert.That(derivedCode, Does.Not.Contain("base.Kind = \"TypeA\";"));
        }

        [Test]
        public async Task XmlOnlyIntermediateShadowedOptionalProtectedDiscriminator_DisambiguatesForwardingOverload()
        {
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var nameProperty = InputFactory.Property("name", InputPrimitiveType.String, isRequired: true);

            var leafModel = InputFactory.Model(
                "XmlLeafProtectedDisc",
                properties: [],
                discriminatedKind: "leaf",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml);

            var midModel = new InputModelType(
                "XmlMidProtectedDisc",
                "Sample.Models",
                "Sample.Models.XmlMidProtectedDisc",
                "public",
                null,
                null,
                "XML-only intermediate model with required string Name and shadowed optional protected-set Kind",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                [nameProperty],
                null,
                [leafModel],
                "mid",
                null,
                new Dictionary<string, InputModelType> { ["leaf"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootModel = new InputModelType(
                "XmlRootProtectedDisc",
                "Sample.Models",
                "Sample.Models.XmlRootProtectedDisc",
                "public",
                null,
                null,
                "XML-only root model with optional protected-set discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                [discriminator],
                null,
                [midModel],
                null,
                discriminator,
                new Dictionary<string, InputModelType> { ["mid"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class XmlRootProtectedDisc
                    {
                        public string Kind { get; protected set; }
                    }

                    public partial class XmlMidProtectedDisc
                    {
                        public new string Kind => base.Kind;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("XmlProtectedDisc.cs", customSource)]));

            var midProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "XmlMidProtectedDisc");
            var midCode = new TypeProviderWriter(midProvider).Write().Content;
            var leafProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "XmlLeafProtectedDisc");
            var leafCode = new TypeProviderWriter(leafProvider).Write().Content;

            Assert.That(midCode, Does.Contain("internal XmlMidProtectedDisc(string kind, string name)"),
                $"XML-only FullConstructor should be (string kind, string name):\n{midCode}");
            Assert.That(midCode, Does.Contain("private protected XmlMidProtectedDisc(string name, string kind, bool isShadowedDiscriminator)"),
                $"XML-only forwarding constructor must be disambiguated from FullConstructor:\n{midCode}");
            Assert.That(midCode, Does.Contain("base.Kind = kind;"));
            Assert.That(leafCode, Does.Contain("public XmlLeafProtectedDisc(string name) : base(name, \"leaf\", true)"),
                $"Leaf must call the disambiguated forwarding overload rather than swapping (kind, name) in FullConstructor:\n{leafCode}");
        }

        [Test]
        public async Task TwoDiscriminatorHierarchy_ShadowedRootDiscriminatorDoesNotInterceptSubkind()
        {
            var rootDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var subDiscriminator = InputFactory.Property("subkind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);

            var leafModel = InputFactory.Model(
                "LeafTwoDisc",
                properties: [],
                discriminatedKind: "leaf",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var midModel = new InputModelType(
                "MidTwoDisc",
                "Sample.Models",
                "Sample.Models.MidTwoDisc",
                "public",
                null,
                null,
                "Intermediate model shadowing Root.Kind while introducing distinct optional Subkind discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [subDiscriminator],
                null,
                [leafModel],
                "mid",
                subDiscriminator,
                new Dictionary<string, InputModelType> { ["leaf"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootModel = new InputModelType(
                "RootTwoDisc",
                "Sample.Models",
                "Sample.Models.RootTwoDisc",
                "public",
                null,
                null,
                "Root model with optional protected-set Kind discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [rootDiscriminator],
                null,
                [midModel],
                null,
                rootDiscriminator,
                new Dictionary<string, InputModelType> { ["mid"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class RootTwoDisc
                    {
                        public string Kind { get; protected set; }
                    }

                    public partial class MidTwoDisc
                    {
                        public new string Kind => base.Kind;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("TwoDisc.cs", customSource)]));

            var midProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MidTwoDisc");
            var midCode = new TypeProviderWriter(midProvider).Write().Content;
            var leafProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "LeafTwoDisc");
            var leafCode = new TypeProviderWriter(leafProvider).Write().Content;

            Assert.That(midCode, Does.Contain("base.Kind = \"mid\";"));
            Assert.That(midCode, Does.Not.Contain("private protected MidTwoDisc(string kind)"),
                $"Mid introduces its own Subkind discriminator and should not emit a Root.Kind forwarding constructor:\n{midCode}");
            Assert.That(leafCode, Does.Contain("public LeafTwoDisc()"));
            Assert.That(leafCode, Does.Not.Contain(": base(\"leaf\")"),
                $"Leaf must not forward its Subkind value into Root.Kind:\n{leafCode}");
            Assert.That(leafCode, Does.Contain("Subkind = \"leaf\";"),
                $"Leaf must assign its own Subkind discriminator:\n{leafCode}");
        }

        [Test]
        public async Task FourLevelHierarchyWithNonDiscriminatedIntermediate_PreservesBaseParametersWhenForwarding()
        {
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var nameProperty = InputFactory.Property("name", InputPrimitiveType.String, isRequired: true);

            var leafModel = InputFactory.Model(
                "LeafFourLevel",
                properties: [],
                discriminatedKind: "leaf",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var mid2Model = new InputModelType(
                "Mid2FourLevel",
                "Sample.Models",
                "Sample.Models.Mid2FourLevel",
                "public",
                null,
                null,
                "Non-discriminated intermediate model between shadowing Mid1 and Leaf",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [],
                null,
                [leafModel],
                null,
                null,
                new Dictionary<string, InputModelType> { ["leaf"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var mid1Model = new InputModelType(
                "Mid1FourLevel",
                "Sample.Models",
                "Sample.Models.Mid1FourLevel",
                "public",
                null,
                null,
                "Intermediate model shadowing Root.Kind",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [],
                null,
                [mid2Model],
                "mid1",
                null,
                new Dictionary<string, InputModelType> { ["leaf"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootModel = new InputModelType(
                "RootFourLevel",
                "Sample.Models",
                "Sample.Models.RootFourLevel",
                "public",
                null,
                null,
                "Root model with required Name and optional protected-set Kind",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [discriminator, nameProperty],
                null,
                [mid1Model],
                null,
                discriminator,
                new Dictionary<string, InputModelType> { ["mid1"] = mid1Model },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class RootFourLevel
                    {
                        public string Kind { get; protected set; }
                    }

                    public partial class Mid1FourLevel
                    {
                        public new string Kind => base.Kind;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, mid1Model, mid2Model, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("FourLevel.cs", customSource)]));

            var mid2Provider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "Mid2FourLevel");
            var mid2Code = new TypeProviderWriter(mid2Provider).Write().Content;
            var leafProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "LeafFourLevel");
            var leafCode = new TypeProviderWriter(leafProvider).Write().Content;

            Assert.That(mid2Code, Does.Contain("private protected Mid2FourLevel(string name, string kind) : base(name, kind)"),
                $"Non-discriminated Mid2 must preserve base parameters when forwarding kind to Mid1:\n{mid2Code}");
            Assert.That(leafCode, Does.Contain("public LeafFourLevel(string name) : base(name, \"leaf\")"),
                $"Leaf should forward both name and discriminator to Mid2:\n{leafCode}");
        }

        [Test]
        public async Task OptionalMultiLevelDiscriminatorShadowedOnIntermediate_EmitsAndCallsForwardingConstructor()
        {
            var rootDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);
            var midDiscriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);

            var leafModel = InputFactory.Model(
                "LeafMultiLevelOpt",
                properties: [],
                discriminatedKind: "leaf",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var midModel = new InputModelType(
                "MidMultiLevelOpt",
                "Sample.Models",
                "Sample.Models.MidMultiLevelOpt",
                "public",
                null,
                null,
                "Intermediate model redeclaring the same optional discriminator while shadowing it",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [midDiscriminator],
                null,
                [leafModel],
                "mid",
                midDiscriminator,
                new Dictionary<string, InputModelType> { ["leaf"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootModel = new InputModelType(
                "RootMultiLevelOpt",
                "Sample.Models",
                "Sample.Models.RootMultiLevelOpt",
                "public",
                null,
                null,
                "Root model with optional protected-set Kind discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [rootDiscriminator],
                null,
                [midModel],
                null,
                rootDiscriminator,
                new Dictionary<string, InputModelType> { ["mid"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class RootMultiLevelOpt
                    {
                        public string Kind { get; protected set; }
                    }

                    public partial class MidMultiLevelOpt
                    {
                        public new string Kind => base.Kind;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("MultiLevelOpt.cs", customSource)]));

            var midProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MidMultiLevelOpt");
            var midCode = new TypeProviderWriter(midProvider).Write().Content;
            var leafProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "LeafMultiLevelOpt");
            var leafCode = new TypeProviderWriter(leafProvider).Write().Content;

            Assert.That(midCode, Does.Contain("private protected MidMultiLevelOpt(string kind)"),
                $"Mid must emit forwarding constructor instead of dropping BuildProtectedInheritanceConstructor:\n{midCode}");
            Assert.That(midCode, Does.Contain("base.Kind = kind;"));
            Assert.That(leafCode, Does.Contain("public LeafMultiLevelOpt() : base(\"leaf\")"),
                $"Leaf should call Mid's forwarding constructor:\n{leafCode}");
        }

        [Test]
        public async Task OptionalInitOnlyBaseDiscriminatorShadowedOnIntermediate_ForwardsDiscriminator()
        {
            var discriminator = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: false, isDiscriminator: true);

            var leafModel = InputFactory.Model(
                "LeafInitDisc",
                properties: [],
                discriminatedKind: "leaf",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json);

            var midModel = new InputModelType(
                "MidInitDisc",
                "Sample.Models",
                "Sample.Models.MidInitDisc",
                "public",
                null,
                null,
                "Intermediate model shadowing optional init-only base discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [],
                null,
                [leafModel],
                "mid",
                null,
                new Dictionary<string, InputModelType> { ["leaf"] = leafModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var rootModel = new InputModelType(
                "RootInitDisc",
                "Sample.Models",
                "Sample.Models.RootInitDisc",
                "public",
                null,
                null,
                "Root model with optional init-only discriminator",
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                [discriminator],
                null,
                [midModel],
                null,
                discriminator,
                new Dictionary<string, InputModelType> { ["mid"] = midModel },
                null,
                false,
                new InputSerializationOptions(),
                false);

            var customSource = """
                namespace Sample.Models
                {
                    public partial class RootInitDisc
                    {
                        public string Kind { get; init; }
                    }

                    public partial class MidInitDisc
                    {
                        public new string Kind => base.Kind;
                    }
                }
                """;

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModelTypes: [rootModel, midModel, leafModel],
                compilation: () => Helpers.GetCompilationFromSourceFilesAsync([("InitDisc.cs", customSource)]));

            var midProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "MidInitDisc");
            var midCode = new TypeProviderWriter(midProvider).Write().Content;
            var leafProvider = (ModelProvider)mockGenerator.Object.OutputLibrary.TypeProviders.Single(t => t.Name == "LeafInitDisc");
            var leafCode = new TypeProviderWriter(leafProvider).Write().Content;

            Assert.That(midCode, Does.Contain("private protected MidInitDisc(string kind)"));
            Assert.That(midCode, Does.Contain("base.Kind = kind;"));
            Assert.That(leafCode, Does.Contain("public LeafInitDisc() : base(\"leaf\")"));
        }
    }
}
