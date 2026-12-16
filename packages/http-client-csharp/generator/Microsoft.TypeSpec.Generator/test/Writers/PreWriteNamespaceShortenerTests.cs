// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Tests.Writers
{
    public class PreWriteNamespaceShortenerTests
    {
        public PreWriteNamespaceShortenerTests()
        {
            MockHelpers.LoadMockGenerator(includeXmlDocs: true);
        }

        [SetUp]
        [TearDown]
        public void ResetShortener()
        {
            MockHelpers.LoadMockGenerator(includeXmlDocs: true);
            PreWriteNamespaceShortener.PrepareForGeneration(null, Array.Empty<TypeProvider>());
        }

        private static string ReadTestData(string fileName, [CallerFilePath] string filePath = "") =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(filePath)!, "TestData", nameof(PreWriteNamespaceShortenerTests), fileName));

        private static CSharpCompilation CreateCompilation(params string[] testDataFiles)
        {
            var references = new MetadataReference[]
            {
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Uri).Assembly.Location),
            };
            var trees = testDataFiles.Select(f => CSharpSyntaxTree.ParseText(ReadTestData(f))).ToArray();
            return CSharpCompilation.Create(
                "TestAssembly",
                trees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        }

        [Test]
        public void PreparingGenerationReplacesOrDisablesShortener()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());
            var previous = PreWriteNamespaceShortener.Current;
            Assert.That(previous, Is.Not.Null);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());
            Assert.That(PreWriteNamespaceShortener.Current, Is.Not.Null.And.Not.SameAs(previous));

            PreWriteNamespaceShortener.PrepareForGeneration(null, Array.Empty<TypeProvider>());
            Assert.That(PreWriteNamespaceShortener.Current, Is.Null);
        }

        [Test]
        public void LoadingMockGeneratorClearsPreviousShortener()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());
            Assert.That(PreWriteNamespaceShortener.Current, Is.Not.Null);

            MockHelpers.LoadMockGenerator();

            Assert.That(PreWriteNamespaceShortener.Current, Is.Null);
        }

        [Test]
        public void ShortensUniqueTypeAndAddsUsing()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            var output = writer.ToString();
            Assert.That(output, Does.Contain("using Alpha;"));
            Assert.That(output, Does.Contain("public UniqueWidget Value;"));
            Assert.That(output, Does.Not.Contain("global::Alpha.UniqueWidget"));
        }

        [Test]
        public void KeepsGlobalWhenTwoAccessibleNamespacesDeclareSameNameAndArity()
        {
            var compilation = CreateCompilation("ConflictAlpha.cs", "ConflictBeta.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Conflict", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Conflict"));
        }

        [Test]
        public void DistinguishesGenericArity()
        {
            var compilation = CreateCompilation("BoxNonGeneric.cs", "BoxGeneric.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                var genericBox = new CSharpType("Box", "Beta", false, false, null, [typeof(string)], true, false);
                writer.Append($"public {genericBox} Value;");
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("public Box<string> Value;"));
            Assert.That(output, Does.Not.Contain("global::Beta.Box"));
        }

        [Test]
        public void KeepsGlobalWhenNameMatchesNamespaceSegment()
        {
            var compilation = CreateCompilation("NamespaceSegmentModels.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Models", "Outer.Models", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Outer.Models.Models"));
        }

        [Test]
        public void ShortensTypeInCurrentNamespaceEvenWhenOtherNamespaceCollides()
        {
            var compilation = CreateCompilation("SharedNameAlpha.cs", "SharedNameSample.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("SharedName", "Sample", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("public SharedName Value;"));
            Assert.That(output, Does.Not.Contain("global::Sample.SharedName"));
        }

        [Test]
        public void KeepsGlobalWhenShadowedByLocalIdentifierInScope()
        {
            var compilation = CreateCompilation("Token.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteDeclaration("Token");
                writer.Append($" = default({new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)});");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token"));
        }

        [Test]
        public void KeepsGlobalForNestedTypes()
        {
            var compilation = CreateCompilation("OuterInner.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            var outer = new CSharpType("Outer", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var inner = new CSharpType("Inner", "Alpha", false, false, outer, Array.Empty<CSharpType>(), true, false);

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {inner} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Outer.Inner"));
        }

        [Test]
        public void KeepsGlobalForDeepGenericNestedTypes()
        {
            var compilation = CreateCompilation("OuterInner.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            var outer = new CSharpType("Outer", "Alpha", false, false, null, [], true, false);
            var middle = new CSharpType("Middle", "Alpha", false, false, outer, [typeof(int)], true, false);
            var inner = new CSharpType("Inner", "Alpha", false, false, middle, [], true, false);

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {inner} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Outer.Middle<int>.Inner"));
        }

        [Test]
        public void KeepsGlobalForNestedTypesWithConstructedDeclaringTypes()
        {
            var compilation = CreateCompilation("OuterInner.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            var outer = new CSharpType("GenericOuter", "Alpha", false, false, null, [new CSharpType(typeof(string))], true, false);
            var middle = new CSharpType("Middle", "Alpha", false, false, outer, [new CSharpType(typeof(int))], true, false);
            var inner = new CSharpType("Inner", "Alpha", false, false, middle, [], true, false);

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {inner} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.GenericOuter<string>.Middle<int>.Inner"));
        }

        [Test]
        public void DisablesShorteningWhenGlobalUsingAliasExists()
        {
            var compilation = CreateCompilation("GlobalUsingAlias.cs", "UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.UniqueWidget"));
        }

        [Test]
        public void DisablesShorteningWhenGlobalUsingStaticExists()
        {
            var compilation = CreateCompilation("GlobalUsingStatic.cs", "UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.UniqueWidget"));
        }

        [Test]
        public void DoesNotAffectHeaderlessCodeWriterWithoutNamespace()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            writer.Append($"{new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)}");

            Assert.That(writer.ToString(false), Is.EqualTo("global::Alpha.UniqueWidget"));
        }

        [Test]
        public void KeepsGlobalWhenShadowedByGeneratedBaseTypeMember()
        {
            var compilation = CreateCompilation("Foo.cs");
            var baseProvider = new TestTypeProvider(
                "BaseModel",
                "Sample",
                properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), "Foo", new AutoPropertyBody(false), new TestTypeProvider("BaseModel", "Sample"))]);
            var derivedProvider = new TestTypeProvider("DerivedModel", "Sample", baseTypeProvider: baseProvider);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [baseProvider, derivedProvider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(derivedProvider);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Foo", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Bar;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Foo"));
        }

        [Test]
        public void KeepsGlobalWhenNestedProviderNameMatchesTopLevelType()
        {
            var compilation = CreateCompilation("Inner.cs");
            var outerProvider = new TestTypeProvider("Outer", "Sample");
            var nestedProvider = new TestTypeProvider("Inner", "Sample", declaringTypeProvider: outerProvider);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [outerProvider, nestedProvider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(nestedProvider);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Inner", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Inner"));
        }

        [Test]
        public void KeepsGlobalWhenEnclosingGenericTypeSharesNameWithNonGenericType()
        {
            var compilation = CreateCompilation("Foo.cs");
            var genericProvider = new TestTypeProvider("Foo", "Sample", typeArguments: [typeof(string)]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [genericProvider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(genericProvider);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Foo", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Foo"));
        }

        [Test]
        public void KeepsGlobalWhenFriendAssemblyInternalTypeCollides()
        {
            var friendCompilation = CSharpCompilation.Create(
                "FriendAssembly",
                [CSharpSyntaxTree.ParseText(ReadTestData("FriendSharedInternal.cs"))],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var mainCompilation = CSharpCompilation.Create(
                "TestAssembly",
                [CSharpSyntaxTree.ParseText(ReadTestData("AlphaSharedInternal.cs"))],
                [
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    friendCompilation.ToMetadataReference()
                ],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            PreWriteNamespaceShortener.PrepareForGeneration(mainCompilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("SharedInternal", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.SharedInternal"));
        }

        [Test]
        public void KeepsGlobalWhenAttributeSuffixCollides()
        {
            var compilation = CreateCompilation("MarkerAttributeAlpha.cs", "MarkerAttributeBeta.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"[{new CSharpType("Marker", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)}]");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Marker"));
        }

        [Test]
        public void KeepsGlobalWhenAttributeEndedNameHasDoubleAttributeCollision()
        {
            var compilation = CreateCompilation("MarkerAttributeEndedAlpha.cs", "MarkerAttributeDoubleBeta.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"[{new CSharpType("MarkerAttribute", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)}]");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.MarkerAttribute"));
        }

        [Test]
        public void KeepsGlobalInsidePreprocessorDirective()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                var widgetType = new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
                var stmt = new IfElsePreprocessorStatement(
                    "NET9_0_OR_GREATER",
                    new ExpressionStatement(new DeclarationExpression(widgetType, "w")));
                stmt.Write(writer);
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.UniqueWidget"));
        }

        [Test]
        public void KeepsGlobalInsideNonCrefXmlDocumentation()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                var widgetType = new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
                var xmlDocs = new XmlDocProvider(new XmlDocSummaryStatement([$"Uses {widgetType}."]));
                writer.WriteXmlDocsNoScope(xmlDocs);
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.UniqueWidget"));
        }

        [Test]
        public void ShortensSimpleTypeCrefInsideXmlDocumentation()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                var widgetType = new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
                var xmlDocs = new XmlDocProvider(new XmlDocSummaryStatement([$"Uses {widgetType:C}."]));
                writer.WriteXmlDocsNoScope(xmlDocs);
            }

            Assert.That(writer.ToString(false), Does.Contain("<see cref=\"UniqueWidget\"/>"));
        }

        [Test]
        public void ShortensXmlDocExceptionCref()
        {
            var compilation = CreateCompilation();
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                var param = new ParameterProvider("value", $"The value.", typeof(string));
                var stmt = new XmlDocExceptionStatement(typeof(ArgumentNullException), [param]);
                stmt.Write(writer);
            }

            Assert.That(writer.ToString(false), Does.Contain("<exception cref=\"ArgumentNullException\">"));
            Assert.That(writer.ToString(false), Does.Not.Contain("global::System.ArgumentNullException"));
        }

        [Test]
        public void DoesNotBlockTypeNameFromPrivateNestedTypeOnBaseClass()
        {
            var compilation = CreateCompilation("BaseWithPrivateNested.cs");
            var baseContent = new CSharpType("BaseContent", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var streamContent = new CSharpType("StreamContent", "Beta", false, false, null, Array.Empty<CSharpType>(), true, false);
            var derived = new TestTypeProvider("DerivedContent", "Sample", baseType: baseContent);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [derived]);
            using var writer = new CodeWriter();
            writer.SetTypeProvider(derived);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"var x = new {streamContent}();");
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("var x = new StreamContent();"));
            Assert.That(output, Does.Not.Contain("global::"));
        }

        [Test]
        public void KeepsGlobalWhenNestedTypeInheritsEnclosingTypeWithPrivateNestedType()
        {
            var compilation = CreateCompilation("BaseWithPrivateNested.cs");
            var baseContentType = new CSharpType("BaseContent", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var streamContent = new CSharpType("StreamContent", "Beta", false, false, null, Array.Empty<CSharpType>(), true, false);
            var nestedDerived = new TestTypeProvider("InnerDerived", "Alpha", baseType: baseContentType);
            var enclosingBase = new TestTypeProvider("BaseContent", "Alpha", nestedTypes: [nestedDerived]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [enclosingBase]);
            using var writer = new CodeWriter();
            writer.SetTypeProvider(enclosingBase);
            using (writer.SetNamespace("Alpha"))
            {
                writer.Append($"var x = new {streamContent}();");
            }

            Assert.That(writer.ToString(false), Does.Contain("var x = new global::Beta.StreamContent();"));
        }

        [Test]
        public void KeepsGlobalInCrefWhenPrivateNestedTypeOnBaseClassShadows()
        {
            var compilation = CreateCompilation("BaseWithPrivateNested.cs");
            var baseContent = new CSharpType("BaseContent", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var streamContent = new CSharpType("StreamContent", "Beta", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("DerivedContent", "Sample", baseType: baseContent);
            var prop = new PropertyProvider($"Uses {streamContent:C}.", MethodSignatureModifiers.Public, streamContent, "Content", new AutoPropertyBody(false), owner);
            var param = new ParameterProvider("value", $"The value.", typeof(string), validation: ParameterValidationType.AssertNotNull);
            var method = new MethodProvider(
                new MethodSignature("Run", $"Runs.", MethodSignatureModifiers.Public, null, null, [param]),
                new MethodBodyStatement[] { new ExpressionStatement(param) },
                owner);
            var derived = new TestTypeProvider("DerivedContent", "Sample", baseType: baseContent, properties: [prop], methods: [method]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [derived]);
            var output = new TypeProviderWriter(derived).Write().Content;

            // Ordinary code still shortens StreamContent, while XML doc cref attributes keep global:: to avoid binding to private nested types on Alpha.BaseContent.
            Assert.That(output, Does.Contain("public StreamContent Content"));
            Assert.That(output, Does.Contain("<see cref=\"global::Beta.StreamContent\"/>"));
            Assert.That(output, Does.Contain("<exception cref=\"global::System.ArgumentNullException\">"));
        }

        [Test]
        public void KeepsGlobalInCrefOnNestedTypeWhenBaseClassHasPrivateNestedType()
        {
            var compilation = CreateCompilation("BaseWithPrivateNested.cs");
            var baseContent = new CSharpType("BaseContent", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var streamContent = new CSharpType("StreamContent", "Beta", false, false, null, Array.Empty<CSharpType>(), true, false);
            var nestedOwner = new TestTypeProvider("InnerDerived", "Sample", baseType: baseContent);
            var prop = new PropertyProvider($"Uses {streamContent:C}.", MethodSignatureModifiers.Public, streamContent, "Content", new AutoPropertyBody(false), nestedOwner);
            var nestedDerived = new TestTypeProvider("InnerDerived", "Sample", baseType: baseContent, properties: [prop]);
            var outer = new TestTypeProvider("OuterModel", "Sample", nestedTypes: [nestedDerived]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [outer]);
            var output = new TypeProviderWriter(outer).Write().Content;

            Assert.That(output, Does.Contain("public StreamContent Content"));
            Assert.That(output, Does.Contain("<see cref=\"global::Beta.StreamContent\"/>"));
        }

        [Test]
        public void KeepsGlobalInCrefWhenReferencedAssemblyHasInternalTypeWithSameName()
        {
            var externalCompilation = CreateCompilation("InternalReferencedType.cs");
            using var peStream = new MemoryStream();
            var emitResult = externalCompilation.Emit(peStream);
            Assert.That(emitResult.Success, Is.True);
            peStream.Position = 0;

            var compilation = CreateCompilation("UniqueWidget.cs")
                .AddReferences(MetadataReference.CreateFromStream(peStream));
            var widgetType = new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var prop = new PropertyProvider($"Uses {widgetType:C}.", MethodSignatureModifiers.Public, widgetType, "Widget", new AutoPropertyBody(false), owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [prop]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);
            var output = new TypeProviderWriter(provider).Write().Content;

            // Ordinary code still shortens UniqueWidget, while XML doc cref keeps global:: because cref lookup sees internal types in referenced assemblies.
            Assert.That(output, Does.Contain("public UniqueWidget Widget"));
            Assert.That(output, Does.Contain("<see cref=\"global::Alpha.UniqueWidget\"/>"));
        }

        [Test]
        public void DoesNotBlockTypeNameFromCustomPartialStaticConstructor()
        {
            var compilation = CreateCompilation("CustomStaticCtorStruct.cs");
            var sym = compilation.GetTypeByMetadataName("Alpha.Models.RedactionCharacter")!;
            var customView = new NamedTypeSymbolProvider(sym, compilation);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [customView]);
            var blocked = PreWriteNamespaceShortener.Current!.CollectBlockedNames(customView);

            Assert.That(blocked, Does.Not.Contain("RedactionCharacter"));
            Assert.That(blocked, Does.Contain("EqualsSign"));
        }

        [Test]
        public void DoesNotBlockTypeNameFromConversionOperatorSignatureName()
        {
            var compilation = CreateCompilation("BinaryContentAlpha.cs");
            var bcType = new CSharpType("BinaryContent", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var param = new ParameterProvider("model", $"The model.", owner.Type);
            var op = new MethodProvider(
                new MethodSignature(
                    "BinaryContent",
                    null,
                    MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Implicit | MethodSignatureModifiers.Operator,
                    bcType,
                    null,
                    [param]),
                Return(Static(bcType).Invoke("Create", param)),
                owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", methods: [op]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);
            var output = new TypeProviderWriter(provider).Write().Content;

            Assert.That(output, Does.Contain("public static implicit operator BinaryContent(SampleModel model)"));
            Assert.That(output, Does.Contain("return BinaryContent.Create(model);"));
            Assert.That(output, Does.Not.Contain("global::Alpha.BinaryContent"));
        }

        [Test]
        public void KeepsGlobalWhenShadowedByObjectMember()
        {
            var compilation = CreateCompilation("ToStringType.cs");
            var provider = new TestTypeProvider("SampleModel", "Sample");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("ToString", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.ToString"));
        }

        [Test]
        public void ReusesCompilationHierarchyMembersForRepeatedLookups()
        {
            var compilation = CreateCompilation("HierarchyMembers.cs");
            var index = CompilationTypeNameIndex.TryBuild(compilation, Array.Empty<TypeProvider>())!;

            var derived = index.GetCompilationHierarchyMembers("Sample.Derived");
            var other = index.GetCompilationHierarchyMembers("Sample.Other");
            var missing = index.GetCompilationHierarchyMembers("Sample.Missing");

            Assert.That(derived, Does.Contain("BaseMember").And.Contain("DerivedMember"));
            Assert.That(other, Does.Contain("OtherMember").And.Not.Contain("DerivedMember"));
            Assert.That(missing, Is.Empty);
            Assert.That(index.GetCompilationHierarchyMembers("Sample.Derived"), Is.SameAs(derived));
            Assert.That(index.GetCompilationHierarchyMembers("Sample.Other"), Is.SameAs(other));
            Assert.That(index.GetCompilationHierarchyMembers("Sample.Missing"), Is.SameAs(missing));
        }

        [Test]
        public void KeepsGlobalWhenNestedAttributeCollidesInBlockedNames()
        {
            var compilation = CreateCompilation("MarkerAttributeAlpha.cs", "BaseModelNestedMarkerAttribute.cs");
            var derived = new TestTypeProvider(
                "DerivedModel",
                "Sample",
                baseType: new CSharpType("BaseModel", "Sample", false, false, null, Array.Empty<CSharpType>(), true, false));
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [derived]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(derived);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"[{new CSharpType("Marker", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)}]");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Marker"));
        }

        [Test]
        public void KeepsGlobalWhenInheritedInterfaceNestedTypeShadows()
        {
            var compilation = CreateCompilation("Token.cs", "BaseInterfaceNestedToken.cs");
            var iface = new TestTypeProvider(
                "IDerived",
                "Sample",
                modifiers: TypeSignatureModifiers.Public | TypeSignatureModifiers.Interface,
                implements: [new CSharpType("IBase", "BaseNs", false, false, null, Array.Empty<CSharpType>(), true, false)]);
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [iface]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(iface);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"{new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Get();");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token"));
        }

        [Test]
        public void KeepsGlobalWhenForwardDeclaredLocalOrLocalFunctionShadows()
        {
            var compilation = CreateCompilation("TokenWithCreateVoid.cs");
            var tokenType = new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var methodBody = new MethodBodyStatements(
            [
                new ExpressionStatement(Static(tokenType).Invoke("Create")),
                new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(object), "Token"), Null)),
            ]);
            var method = new MethodProvider(
                new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                methodBody,
                new TestTypeProvider("SampleModel", "Sample"));
            var provider = new TestTypeProvider("SampleModel", "Sample", methods: [method]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteMethod(method);
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token.Create()"));
        }

        [Test]
        public void KeepsGlobalWhenDisambiguatedDuplicateDeclarationShadowsType()
        {
            var compilation = CreateCompilation("Token0WithCreateVoid.cs");
            var token0Type = new CSharpType("Token0", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var methodBody = new MethodBodyStatements(
            [
                new ExpressionStatement(Static(token0Type).Invoke("Create")),
                new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(object), "Token"), Null)),
                new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(object), "Token"), Null)),
            ]);
            var method = new MethodProvider(
                new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                methodBody,
                new TestTypeProvider("SampleModel", "Sample"));
            var provider = new TestTypeProvider("SampleModel", "Sample", methods: [method]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteMethod(method);
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("Token0 = null;"));
            Assert.That(output, Does.Contain("global::Alpha.Token0.Create()"));
        }

        [Test]
        public void KeepsGlobalWhenVerbatimIdentifierForwardDeclaresLocal()
        {
            var compilation = CreateCompilation("TokenWithCreateVoid.cs");
            var tokenType = new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var methodBody = new MethodBodyStatements(
            [
                new ExpressionStatement(Static(tokenType).Invoke("Create")),
                new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(object), "@Token"), Null)),
            ]);
            var method = new MethodProvider(
                new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                methodBody,
                new TestTypeProvider("SampleModel", "Sample"));
            var provider = new TestTypeProvider("SampleModel", "Sample", methods: [method]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteMethod(method);
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token.Create()"));
        }

        [Test]
        public void KeepsGlobalWhenUnicodeEscapedIdentifierForwardDeclaresLocal()
        {
            var compilation = CreateCompilation("TokenWithCreateVoid.cs");
            var tokenType = new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var methodBody = new MethodBodyStatements(
            [
                new ExpressionStatement(Static(tokenType).Invoke("Create")),
                new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(object), "\\u0054" + "Token"[1..]), Null)),
            ]);
            var method = new MethodProvider(
                new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                methodBody,
                new TestTypeProvider("SampleModel", "Sample"));
            var provider = new TestTypeProvider("SampleModel", "Sample", methods: [method]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteMethod(method);
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token.Create()"));
        }

        [Test]
        public void KeepsGlobalWhenInheritedNestedBaseFieldIsDisambiguatedByEnclosingField()
        {
            var compilation = CreateCompilation("Token0WithCreateVoid.cs");
            var token0Type = new CSharpType("Token0", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var placeholder = new TestTypeProvider("Outer", "Sample");
            var outer = new TestTypeProvider(
                "Outer",
                "Sample",
                fields: [new FieldProvider(FieldModifiers.Private, typeof(object), "Token", placeholder)]);
            var nestedBase = new TestTypeProvider(
                "NestedBase",
                "Sample",
                fields: [new FieldProvider(FieldModifiers.Protected, typeof(object), "Token", outer)],
                declaringTypeProvider: outer);
            var derivedMethod = new MethodProvider(
                new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                new ExpressionStatement(Static(token0Type).Invoke("Create")),
                placeholder);
            var derived = new TestTypeProvider(
                "Derived",
                "Sample",
                methods: [derivedMethod],
                baseTypeProvider: nestedBase);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [outer, nestedBase, derived]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(derived);
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteMethod(derivedMethod);
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token0.Create()"));
        }

        [Test]
        public void HandlesCustomCodeViewFieldWithEmptyArrayAttribute()
        {
            var compilation = CreateCompilation("TokenWithCreateVoid.cs", "CustomFieldEmptyArrayAttribute.cs");
            var customSymbol = compilation.GetTypeByMetadataName("Sample.CustomModel");
            Assert.That(customSymbol, Is.Not.Null);
            var customView = new NamedTypeSymbolProvider(customSymbol!, compilation);
            var provider = new TestTypeProvider("DerivedModel", "Sample", baseTypeProvider: customView);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token"));
        }

        [Test]
        public void KeepsGlobalWhenPropertySetterShadowsImplicitValueParameter()
        {
            var compilation = CreateCompilation("ValueTypeWithCreateInt.cs");
            var valueType = new CSharpType("value", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var blockProp = new PropertyProvider(
                null,
                MethodSignatureModifiers.Public,
                typeof(int),
                "BlockProp",
                new MethodPropertyBody(Return(Literal(0)), new ExpressionStatement(Static(valueType).Invoke("Create"))),
                owner);
            var exprProp = new PropertyProvider(
                null,
                MethodSignatureModifiers.Public,
                typeof(int),
                "ExprProp",
                new ExpressionPropertyBody(Literal(0), Static(valueType).Invoke("Create")),
                owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [blockProp, exprProp]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteProperty(blockProp);
                writer.WriteProperty(exprProp);
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Not.Contain(" value.Create()"));
            Assert.That(output.Split("global::Alpha.value.Create()").Length - 1, Is.EqualTo(2));
        }

        [Test]
        public void KeepsGlobalInCastExpression()
        {
            var compilation = CreateCompilation("CastTypes.cs");
            var tokenType = new CSharpType("Token", "Alpha", false, true, null, Array.Empty<CSharpType>(), true, false);
            var genericBoxType = new CSharpType("Box", "Alpha", false, true, null, [typeof(int)], true, false);
            var negativeCast = new CastExpression(Literal(-1), tokenType);
            var negativeGenericCast = new CastExpression(Literal(-1), genericBoxType);
            var safeCast = new CastExpression(This, tokenType);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                negativeCast.Write(writer);
                writer.WriteLine();
                negativeGenericCast.Write(writer);
                writer.WriteLine();
                safeCast.Write(writer);
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("((global::Alpha.Token)-1)"));
            Assert.That(output, Does.Contain("((global::Alpha.Box<int>)-1)"));
            Assert.That(output, Does.Contain("((Token)this)"));
        }

        [Test]
        public void KeepsGlobalWhenProtectedNestedBaseFromReferencedAssemblyShadows()
        {
            var externalCompilation = CreateCompilation("ProtectedNestedBase.cs");
            using var peStream = new System.IO.MemoryStream();
            var emitResult = externalCompilation.Emit(peStream);
            Assert.That(emitResult.Success, Is.True);
            peStream.Position = 0;

            var compilation = CreateCompilation("Token.cs")
                .AddReferences(MetadataReference.CreateFromStream(peStream));
            var outerType = new CSharpType("Outer", "External", false, false, null, Array.Empty<CSharpType>(), true, false);
            var protectedBaseType = new CSharpType("Base", "External", false, false, outerType, Array.Empty<CSharpType>(), true, false);
            var derived = new TestTypeProvider("Derived", "Sample", baseType: protectedBaseType);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [derived]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(derived);
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.Token"));
        }

        [Test]
        public async Task RoslynSimplificationOutputMatchesWithPreWriteShorteningOnAndOff()
        {
            string externalSource = ReadTestData("RoslynParityExternal.cs");
            var compilation = CreateCompilation("RoslynParityExternal.cs");
            var widgetType = new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var conflictType = new CSharpType("Conflict", "Beta", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var prop1 = new PropertyProvider(null, MethodSignatureModifiers.Public, widgetType, "Widget", new AutoPropertyBody(false), owner);
            var prop2 = new PropertyProvider(null, MethodSignatureModifiers.Public, conflictType, "Item", new AutoPropertyBody(false), owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [prop1, prop2]);

            string offRaw = new TypeProviderWriter(provider).Write().Content;
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);
            string onRaw = new TypeProviderWriter(provider).Write().Content;

            Assert.That(offRaw, Does.Contain("global::Alpha.UniqueWidget"));
            Assert.That(onRaw, Does.Not.Contain("global::Alpha.UniqueWidget"));
            Assert.That(onRaw, Does.Contain("global::Beta.Conflict"));

            string offReduced = await SimplifyWithRoslynAsync(offRaw, externalSource);
            string onReduced = await SimplifyWithRoslynAsync(onRaw, externalSource);

            Assert.That(onReduced, Is.EqualTo(offReduced));
        }

        [Test]
        public void KeepsGlobalWhenGeneratedTypeUsesVerbatimOrEscapedIdentifier()
        {
            const string tokenName = "Token";
            var generatedNames = new[]
            {
                $"@{tokenName}",
                "\\u0054" + tokenName[1..],
                tokenName[..2] + "\u200C" + tokenName[2..],
            };
            foreach (var generatedName in generatedNames)
            {
                var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                var tokenType = new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
                var generatedToken = new TestTypeProvider(generatedName, "Sample");
                var methodBody = new MethodBodyStatements(
                [
                    new ExpressionStatement(Static(tokenType).Invoke("Create")),
                ]);
                var consumer = new TestTypeProvider("Consumer", "Sample");
                var method = new MethodProvider(
                    new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                    methodBody,
                    consumer);
                consumer = new TestTypeProvider("Consumer", "Sample", methods: [method]);

                AssertRoslynDifferentialParity(
                    compilation,
                    [generatedToken, consumer],
                    externalSources: [ReadTestData("TokenWithCreateVoid.cs")],
                    caseName: $"GeneratedType={generatedName}");
            }
        }

        [Test]
        public void KeepsGlobalWhenFormatCharacterIdentifierForwardDeclaresLocal()
        {
            var compilation = CreateCompilation("TokenWithCreateVoid.cs");
            var tokenType = new CSharpType("Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            const string tokenName = "Token";
            var formatLocalName = tokenName[..2] + "\u200C" + tokenName[2..];
            var methodBody = new MethodBodyStatements(
            [
                new ExpressionStatement(Static(tokenType).Invoke("Create")),
                new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(object), formatLocalName), Null)),
            ]);
            var method = new MethodProvider(
                new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                methodBody,
                new TestTypeProvider("SampleModel", "Sample"));
            var provider = new TestTypeProvider("SampleModel", "Sample", methods: [method]);

            var (offContent, onContent) = AssertRoslynDifferentialParity(
                compilation,
                [provider],
                externalSources: [ReadTestData("TokenWithCreateVoid.cs")],
                caseName: "FormatCharForwardLocal");

            Assert.That(onContent[0], Does.Contain("global::Alpha.Token.Create()"));
            // Name allocation must remain unchanged (the local retains its declared spelling).
            Assert.That(onContent[0], Does.Contain($"object {formatLocalName} = null;"));
            Assert.That(offContent[0], Does.Contain($"object {formatLocalName} = null;"));
        }

        [Test]
        public void RoslynDifferentialSelfCheckMatrix_PreservesCompilationAndSymbolParity()
        {
            const string tokenName = "Token";
            var tokenType = new CSharpType(tokenName, "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var externalSource = ReadTestData("TokenWithCreateVoid.cs");
            var nonJoinerToken = tokenName[..2] + "\u200C" + tokenName[2..];
            var joinerToken = tokenName[..2] + "\u200D" + tokenName[2..];
            var lexicalForms = new[]
            {
                tokenName,
                $"@{tokenName}",
                "\\u0054" + tokenName[1..],
                nonJoinerToken,
                joinerToken,
                $"@{nonJoinerToken}",
            };

            // Combinatorial sweep: lexical forms x collision kinds x multiple usage sites
            // (static invocation, typeof, object creation, cast, property/return types, attributes).
            foreach (var lex in lexicalForms)
            {
                // 1. Colliding generated type in same namespace
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var colliding = new TestTypeProvider(lex, "Sample");
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, includeTypeUsages: true);
                    AssertRoslynDifferentialParity(compilation, [colliding, consumer], [externalSource], $"GeneratedType[{lex}]");
                }

                // 2. Colliding generated namespace segment
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var other = new TestTypeProvider("Helper", $"Sample.{lex}");
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, includeTypeUsages: true);
                    AssertRoslynDifferentialParity(compilation, [other, consumer], [externalSource], $"NamespaceSegment[{lex}]");
                }

                // 3. Colliding field
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var field = new FieldProvider(FieldModifiers.Private, typeof(int), lex, owner);
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, fields: [field], includeTypeUsages: true);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"Field[{lex}]");
                }

                // 4. Colliding property
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var prop = new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(int), lex, new AutoPropertyBody(false), owner);
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, properties: [prop], includeTypeUsages: true);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"Property[{lex}]");
                }

                // 5. Colliding method
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var helper = new MethodProvider(
                        new MethodSignature(lex, null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                        MethodBodyStatement.Empty,
                        owner);
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, extraMethods: [helper], includeTypeUsages: true);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"Method[{lex}]");
                }

                // 6. Colliding parameter
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var param = new ParameterProvider(lex, $"", typeof(int));
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, parameters: [param], includeTypeUsages: true);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"Parameter[{lex}]");
                }

                // 7. Forward-declared local
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var consumer = BuildTokenConsumerWithForwardLocal("Consumer", "Sample", tokenType, lex);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"ForwardLocal[{lex}]");
                }

                // 8. Colliding nested type
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var nested = new TestTypeProvider(lex, "Sample", declaringTypeProvider: owner);
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, nestedTypes: [nested], includeTypeUsages: true);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"NestedType[{lex}]");
                }

                // 9. foreach loop variable
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var itemsParam = new ParameterProvider("items", $"", typeof(object[]));
                    var loop = new ForEachStatement(typeof(object), lex, itemsParam, false, out _);
                    loop.Add(new ExpressionStatement(Static(tokenType).Invoke("Create")));
                    var method = new MethodProvider(
                        new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, [itemsParam]),
                        loop,
                        owner);
                    var consumer = new TestTypeProvider("Consumer", "Sample", methods: [method]);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"ForEach[{lex}]");
                }

                // 10. catch variable
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var tryCatch = new TryCatchFinallyStatement(
                        new TryExpression(new ExpressionStatement(Static(tokenType).Invoke("Create"))),
                        new CatchExpression(
                            new DeclarationExpression(typeof(Exception), lex),
                            new ExpressionStatement(Static(tokenType).Invoke("Create"))));
                    var method = new MethodProvider(
                        new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                        tryCatch,
                        owner);
                    var consumer = new TestTypeProvider("Consumer", "Sample", methods: [method]);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"Catch[{lex}]");
                }

                // 11. Lambda parameter
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var lambda = new FuncExpression([new CodeWriterDeclaration(lex)], Static(tokenType).Invoke("Create"));
                    var method = new MethodProvider(
                        new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                        new MethodBodyStatements(
                        [
                            new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(Action<object>), "action"), lambda)),
                        ]),
                        owner);
                    var consumer = new TestTypeProvider("Consumer", "Sample", methods: [method]);
                    AssertRoslynDifferentialParity(compilation, [consumer], [externalSource], $"LambdaParam[{lex}]");
                }

                // 12. Attribute suffix collision ([Token] vs Sample.<lex>Attribute)
                {
                    var attrExternalSource = ReadTestData("TokenAttribute.cs");
                    var compilation = CreateCompilation("TokenAttribute.cs");
                    var tokenAttrType = new CSharpType(tokenName, "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
                    var collidingAttr = new TestTypeProvider($"{lex}Attribute", "Sample", baseType: typeof(Attribute));
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var method = new MethodProvider(
                        new MethodSignature(
                            "Run",
                            null,
                            MethodSignatureModifiers.Public,
                            null,
                            null,
                            Array.Empty<ParameterProvider>(),
                            Attributes: [new AttributeStatement(tokenAttrType)]),
                        MethodBodyStatement.Empty,
                        owner);
                    var consumer = new TestTypeProvider("Consumer", "Sample", methods: [method]);
                    AssertRoslynDifferentialParity(compilation, [collidingAttr, consumer], [attrExternalSource], $"AttributeSuffix[{lex}]");
                }
            }

            // Targeted special scenarios
            var targetedScenarios = new (string Name, Func<(CSharpCompilation Compilation, TypeProvider[] Providers, string[] ExternalSources)> Build)[]
            {
                ("ClassGenericTypeParameter", () =>
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var typeParam = new CSharpType(typeof(GenericTokenHolder<>).GetGenericArguments()[0]);
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, typeArguments: [typeParam], includeTypeUsages: true);
                    return (compilation, [consumer], [externalSource]);
                }),
                ("MethodGenericTypeParameter", () =>
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var typeParam = new CSharpType(typeof(GenericTokenHolder<>).GetGenericArguments()[0]);
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, methodGenericArguments: [typeParam], includeTypeUsages: true);
                    return (compilation, [consumer], [externalSource]);
                }),
                ("VerbatimGeneratedBaseMatchingCustomPartialBase", () =>
                {
                    var customBaseSource = ReadTestData("CustomPartialBaseWithTokenField.cs");
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs", "CustomPartialBaseWithTokenField.cs");
                    var baseProvider = new TestTypeProvider("@Base", "Sample");
                    var derived = BuildTokenConsumer("Derived", "Sample", tokenType, baseTypeProvider: baseProvider, includeTypeUsages: true);
                    return (compilation, [baseProvider, derived], [externalSource, customBaseSource]);
                }),
                ("FormatCharCodeWriterDeclarationPreservesAllocation", () =>
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var owner = new TestTypeProvider("Consumer", "Sample");
                    var first = new VariableExpression(typeof(object), nonJoinerToken);
                    var second = new VariableExpression(typeof(object), nonJoinerToken);
                    var runMethod = new MethodProvider(
                        new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                        new MethodBodyStatements(
                        [
                            new ExpressionStatement(Static(tokenType).Invoke("Create")),
                            Declare(first, Null),
                            Declare(second, Null),
                        ]),
                        owner);
                    var consumer = new TestTypeProvider("Consumer", "Sample", methods: [runMethod]);
                    return (compilation, [consumer], [externalSource]);
                }),
                ("NonSimpleReferencedCSharpTypeStaysQualified", () =>
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var escapedTokenType = new CSharpType("@Token", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
                    var consumer = BuildTokenConsumer("Consumer", "Sample", escapedTokenType, includeTypeUsages: true);
                    return (compilation, [consumer], [externalSource]);
                }),
                ("SimpleUnambiguousShortening", () =>
                {
                    var compilation = CreateCompilation("TokenWithCreateVoid.cs");
                    var consumer = BuildTokenConsumer("Consumer", "Sample", tokenType, includeTypeUsages: true);
                    return (compilation, [consumer], [externalSource]);
                }),
            };

            foreach (var (name, build) in targetedScenarios)
            {
                var (compilation, providers, externalSources) = build();
                AssertRoslynDifferentialParity(compilation, providers, externalSources, name);
            }
        }

        private static TestTypeProvider BuildTokenConsumer(
            string name,
            string @namespace,
            CSharpType tokenType,
            FieldProvider[]? fields = null,
            PropertyProvider[]? properties = null,
            ParameterProvider[]? parameters = null,
            MethodProvider[]? extraMethods = null,
            TypeProvider[]? nestedTypes = null,
            TypeProvider? baseTypeProvider = null,
            CSharpType[]? typeArguments = null,
            CSharpType[]? methodGenericArguments = null,
            bool includeTypeUsages = false)
        {
            var owner = new TestTypeProvider(name, @namespace);
            var bodyStatements = new List<MethodBodyStatement>
            {
                new ExpressionStatement(Static(tokenType).Invoke("Create")),
            };

            if (includeTypeUsages)
            {
                bodyStatements.Add(new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(Type), "tokenRuntimeType"), TypeOf(tokenType))));
                bodyStatements.Add(new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(tokenType, "created"), New.Instance(tokenType))));
                bodyStatements.Add(new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(tokenType, "casted"), new CastExpression(Null, tokenType))));
            }

            var runMethod = new MethodProvider(
                new MethodSignature(
                    "Run",
                    null,
                    MethodSignatureModifiers.Public,
                    includeTypeUsages ? tokenType : null,
                    null,
                    parameters ?? Array.Empty<ParameterProvider>(),
                    GenericArguments: methodGenericArguments),
                includeTypeUsages
                    ? new MethodBodyStatements([.. bodyStatements, Return(Null)])
                    : new MethodBodyStatements(bodyStatements),
                owner);
            var allProperties = includeTypeUsages
                ? (properties ?? Array.Empty<PropertyProvider>()).Append(
                    new PropertyProvider(null, MethodSignatureModifiers.Public, tokenType, "TokenValue", new AutoPropertyBody(false), owner)).ToArray()
                : properties;
            var methods = extraMethods is null ? [runMethod] : new[] { runMethod }.Concat(extraMethods).ToArray();
            return new TestTypeProvider(
                name,
                @namespace,
                fields: fields,
                properties: allProperties,
                methods: methods,
                nestedTypes: nestedTypes,
                baseTypeProvider: baseTypeProvider,
                typeArguments: typeArguments);
        }

        private static TestTypeProvider BuildTokenConsumerWithForwardLocal(
            string name,
            string @namespace,
            CSharpType tokenType,
            string localName)
        {
            var owner = new TestTypeProvider(name, @namespace);
            var runMethod = new MethodProvider(
                new MethodSignature("Run", null, MethodSignatureModifiers.Public, null, null, Array.Empty<ParameterProvider>()),
                new MethodBodyStatements(
                [
                    new ExpressionStatement(Static(tokenType).Invoke("Create")),
                    new ExpressionStatement(new AssignmentExpression(new DeclarationExpression(typeof(object), localName), Null)),
                ]),
                owner);
            return new TestTypeProvider(name, @namespace, methods: [runMethod]);
        }

        /// <summary>
        /// Differential self-check: emits providers with pre-write shortening OFF vs ON, compiles both
        /// with Roslyn, and verifies zero errors plus identical semantic symbol resolution for all invocations.
        /// </summary>
        private static (string[] OffSources, string[] OnSources) AssertRoslynDifferentialParity(
            CSharpCompilation inputCompilation,
            TypeProvider[] providers,
            string[] externalSources,
            string caseName)
        {
            // Baseline: pre-write shortening OFF
            PreWriteNamespaceShortener.PrepareForGeneration(null, Array.Empty<TypeProvider>());
            var offSources = providers.Select(p => new TypeProviderWriter(p).Write().Content).ToArray();

            // Candidate: pre-write shortening ON
            PreWriteNamespaceShortener.PrepareForGeneration(inputCompilation, providers);
            var onSources = providers.Select(p => new TypeProviderWriter(p).Write().Content).ToArray();

            // Reset static state for subsequent tests.
            PreWriteNamespaceShortener.PrepareForGeneration(null, Array.Empty<TypeProvider>());

            var offCompilation = CompileGeneratedSources(externalSources, offSources);
            var onCompilation = CompileGeneratedSources(externalSources, onSources);

            var offErrors = offCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            var onErrors = onCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();

            Assert.That(offErrors, Is.Empty, $"[{caseName}] Baseline (pre-write OFF) failed to compile:\n{string.Join("\n", offErrors.Select(d => d.ToString()))}");
            Assert.That(onErrors, Is.Empty, $"[{caseName}] Candidate (pre-write ON) introduced compile errors:\n{string.Join("\n", onErrors.Select(d => d.ToString()))}");

            // Semantic symbol parity: every invocation, type reference, and attribute in each generated tree must bind identically.
            for (int i = 0; i < providers.Length; i++)
            {
                var offTree = offCompilation.SyntaxTrees[externalSources.Length + i];
                var onTree = onCompilation.SyntaxTrees[externalSources.Length + i];
                var offModel = offCompilation.GetSemanticModel(offTree);
                var onModel = onCompilation.GetSemanticModel(onTree);
                var offRoot = offTree.GetRoot();
                var onRoot = onTree.GetRoot();

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>(),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>(),
                    n => offModel.GetSymbolInfo(n).Symbol,
                    n => onModel.GetSymbolInfo(n).Symbol,
                    caseName,
                    "invocation");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.AttributeSyntax>(),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.AttributeSyntax>(),
                    n => offModel.GetSymbolInfo(n).Symbol,
                    n => onModel.GetSymbolInfo(n).Symbol,
                    caseName,
                    "attribute");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax>().Select(p => p.Type),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax>().Select(p => p.Type),
                    n => offModel.GetTypeInfo(n).Type,
                    n => onModel.GetTypeInfo(n).Type,
                    caseName,
                    "property type");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>().Select(f => f.Declaration.Type),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>().Select(f => f.Declaration.Type),
                    n => offModel.GetTypeInfo(n).Type,
                    n => onModel.GetTypeInfo(n).Type,
                    caseName,
                    "field type");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().Select(m => m.ReturnType),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().Select(m => m.ReturnType),
                    n => offModel.GetTypeInfo(n).Type,
                    n => onModel.GetTypeInfo(n).Type,
                    caseName,
                    "method return type");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ParameterSyntax>().Where(p => p.Type is not null).Select(p => p.Type!),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ParameterSyntax>().Where(p => p.Type is not null).Select(p => p.Type!),
                    n => offModel.GetTypeInfo(n).Type,
                    n => onModel.GetTypeInfo(n).Type,
                    caseName,
                    "parameter type");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.CastExpressionSyntax>().Select(c => c.Type),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.CastExpressionSyntax>().Select(c => c.Type),
                    n => offModel.GetTypeInfo(n).Type,
                    n => onModel.GetTypeInfo(n).Type,
                    caseName,
                    "cast type");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax>(),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax>(),
                    n => offModel.GetTypeInfo(n).Type,
                    n => onModel.GetTypeInfo(n).Type,
                    caseName,
                    "object creation type");

                AssertNodeSymbolParity(
                    offRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeOfExpressionSyntax>().Select(t => t.Type),
                    onRoot.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeOfExpressionSyntax>().Select(t => t.Type),
                    n => offModel.GetTypeInfo(n).Type,
                    n => onModel.GetTypeInfo(n).Type,
                    caseName,
                    "typeof type");
            }

            return (offSources, onSources);
        }

        private static void AssertNodeSymbolParity<TNode>(
            IEnumerable<TNode> offNodes,
            IEnumerable<TNode> onNodes,
            Func<TNode, ISymbol?> getOffSymbol,
            Func<TNode, ISymbol?> getOnSymbol,
            string caseName,
            string kind)
            where TNode : SyntaxNode
        {
            var offList = offNodes.ToArray();
            var onList = onNodes.ToArray();
            Assert.That(onList.Length, Is.EqualTo(offList.Length), $"[{caseName}] {kind} count mismatch.");

            for (int j = 0; j < offList.Length; j++)
            {
                var offSym = getOffSymbol(offList[j]);
                var onSym = getOnSymbol(onList[j]);
                Assert.That(onSym, Is.Not.Null, $"[{caseName}] Candidate {kind} failed to bind: {onList[j]}");
                Assert.That(
                    onSym!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    Is.EqualTo(offSym!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)),
                    $"[{caseName}] Symbol mismatch for {kind} {onList[j]}");
            }
        }

        private static CSharpCompilation CompileGeneratedSources(string[] externalSources, string[] generatedSources)
        {
            var trees = new List<SyntaxTree>(externalSources.Length + generatedSources.Length);
            foreach (var src in externalSources)
            {
                trees.Add(CSharpSyntaxTree.ParseText(src));
            }
            foreach (var src in generatedSources)
            {
                trees.Add(CSharpSyntaxTree.ParseText(src));
            }

            return CSharpCompilation.Create(
                "DifferentialCheck",
                trees,
                [
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                ],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        }

        [Test]
        public void GateDisablesShorteningWhenDisableRoslynReduceOrCustomRewriterIsConfigured()
        {
            var compilation = CreateCompilation("UniqueWidget.cs");

            MockHelpers.LoadMockGenerator(configuration: """{ "disable-roslyn-reduce": true }""");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());
            Assert.That(PreWriteNamespaceShortener.Current, Is.Null);

            MockHelpers.LoadMockGenerator(includeXmlDocs: true);
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());
            Assert.That(PreWriteNamespaceShortener.Current, Is.Not.Null);

            CodeModelGenerator.Instance.AddRewriter(new NoOpRewriter());
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());
            Assert.That(PreWriteNamespaceShortener.Current, Is.Null);

            // Restore clean mock generator for subsequent tests.
            MockHelpers.LoadMockGenerator(includeXmlDocs: true);
        }

        private static async Task<string> SimplifyWithRoslynAsync(string generatedSource, string externalSource)
        {
            using var workspace = new AdhocWorkspace();
            var project = workspace.AddProject("ParityTest", LanguageNames.CSharp)
                .AddMetadataReferences(
                [
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                ])
                .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            project = project.AddDocument("External.cs", externalSource).Project;
            var doc = project.AddDocument("Generated.cs", generatedSource);
            var root = (await doc.GetSyntaxRootAsync())!.WithAdditionalAnnotations(Simplifier.Annotation);
            doc = doc.WithSyntaxRoot(root);
            var reduced = await Simplifier.ReduceAsync(doc);
            return (await reduced.GetTextAsync()).ToString();
        }

        private sealed class GenericTokenHolder<Token>
        {
        }

        private sealed class NoOpRewriter : LibraryRewriter
        {
        }

        private sealed class TestTypeProvider : TypeProvider
        {
            private readonly string _name;
            private readonly string _namespace;
            private readonly FieldProvider[] _fields;
            private readonly PropertyProvider[] _properties;
            private readonly ConstructorProvider[] _constructors;
            private readonly MethodProvider[] _methods;
            private readonly TypeProvider[] _nestedTypes;
            private readonly TypeProvider? _baseTypeProvider;
            private readonly CSharpType? _baseType;
            private readonly TypeProvider? _declaringTypeProvider;
            private readonly TypeSignatureModifiers _modifiers;
            private readonly CSharpType[] _implements;
            private readonly CSharpType[] _typeArguments;

            public TestTypeProvider(
                string name,
                string @namespace,
                FieldProvider[]? fields = null,
                PropertyProvider[]? properties = null,
                ConstructorProvider[]? constructors = null,
                MethodProvider[]? methods = null,
                TypeProvider[]? nestedTypes = null,
                TypeProvider? baseTypeProvider = null,
                CSharpType? baseType = null,
                TypeProvider? declaringTypeProvider = null,
                TypeSignatureModifiers modifiers = TypeSignatureModifiers.Public | TypeSignatureModifiers.Partial | TypeSignatureModifiers.Class,
                CSharpType[]? implements = null,
                CSharpType[]? typeArguments = null)
            {
                _name = name;
                _namespace = @namespace;
                _fields = fields ?? Array.Empty<FieldProvider>();
                _properties = properties ?? Array.Empty<PropertyProvider>();
                _constructors = constructors ?? Array.Empty<ConstructorProvider>();
                _methods = methods ?? Array.Empty<MethodProvider>();
                _nestedTypes = nestedTypes ?? Array.Empty<TypeProvider>();
                _baseTypeProvider = baseTypeProvider;
                _baseType = baseType;
                _declaringTypeProvider = declaringTypeProvider;
                _modifiers = modifiers;
                _implements = implements ?? Array.Empty<CSharpType>();
                _typeArguments = typeArguments ?? Array.Empty<CSharpType>();
            }

            protected override string BuildRelativeFilePath() => $"{_name}.cs";
            protected override string BuildName() => _name;
            protected override string BuildNamespace() => _namespace;
            protected override CSharpType[] GetTypeArguments() => _typeArguments;
            protected override TypeSignatureModifiers BuildDeclarationModifiers() => _modifiers;
            protected internal override FieldProvider[] BuildFields() => _fields;
            protected internal override PropertyProvider[] BuildProperties() => _properties;
            protected internal override ConstructorProvider[] BuildConstructors() => _constructors;
            protected internal override MethodProvider[] BuildMethods() => _methods;
            protected override TypeProvider[] BuildNestedTypes() => _nestedTypes;
            protected override CSharpType? BuildBaseType() => _baseType ?? _baseTypeProvider?.Type;
            internal override TypeProvider? BaseTypeProvider => _baseTypeProvider;
            protected override TypeProvider? BuildDeclaringTypeProvider() => _declaringTypeProvider;
            protected internal override CSharpType[] BuildImplements() => _implements;
        }
    }
}
