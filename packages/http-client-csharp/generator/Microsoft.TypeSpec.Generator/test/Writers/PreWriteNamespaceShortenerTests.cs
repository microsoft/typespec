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
        public void KeepsGlobalWhenNameMatchesNamespaceInEnclosingScope()
        {
            var compilation = CreateCompilation("NamespaceSegmentModels.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Outer.Sub"))
            {
                writer.Append($"public {new CSharpType("Models", "Outer.Models", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Outer.Models.Models"));
        }

        [Test]
        public void ShortensTypeWhenNameMatchesOnlyUnrelatedNestedNamespaceSegment()
        {
            var compilation = CreateCompilation("UnrelatedUriHelper.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType(typeof(Uri))} Endpoint;");
            }

            var output = writer.ToString();
            Assert.That(output, Does.Contain("using System;"));
            Assert.That(output, Does.Contain("public Uri Endpoint;"));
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
                new AttributeStatement(new CSharpType("Marker", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)).Write(writer);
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
                new AttributeStatement(new CSharpType("MarkerAttribute", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)).Write(writer);
            }

            Assert.That(writer.ToString(false), Does.Contain("global::Alpha.MarkerAttribute"));
        }

        [Test]
        public void ShortensNonAttributeTypeEvenWhenAttributeSuffixTypeExists()
        {
            var compilation = CreateCompilation("OptionalAlpha.cs", "OptionalAttributeBeta.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                writer.Append($"public {new CSharpType("Optional", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)} Value;");
            }

            Assert.That(writer.ToString(false), Does.Contain("public Optional Value;"));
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
                    new ExpressionStatement(new DeclarationExpression(widgetType, "w")),
                    new ExpressionStatement(new DeclarationExpression(widgetType, "wElse")));
                stmt.Write(writer);
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("global::Alpha.UniqueWidget w"));
            Assert.That(output, Does.Contain("global::Alpha.UniqueWidget wElse"));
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
        public void ShortensFrameworkTypeAbsentFromCompilationReferencesWhenNoCollisionExists()
        {
            var minimalCompilation = CSharpCompilation.Create(
                "MinimalAssembly",
                Array.Empty<SyntaxTree>(),
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            PreWriteNamespaceShortener.PrepareForGeneration(minimalCompilation, Array.Empty<TypeProvider>());
            using (var writer = new CodeWriter())
            {
                using (writer.SetNamespace("Sample"))
                {
                    writer.Append($"public {new CSharpType(typeof(Uri))} Endpoint;");
                }

                var output = writer.ToString();
                Assert.That(output, Does.Contain("using System;"));
                Assert.That(output, Does.Contain("public Uri Endpoint;"));
            }

            var collidingCompilation = CSharpCompilation.Create(
                "CollidingAssembly",
                [CSharpSyntaxTree.ParseText(ReadTestData("CustomUri.cs"))],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            PreWriteNamespaceShortener.PrepareForGeneration(collidingCompilation, Array.Empty<TypeProvider>());
            using (var writer = new CodeWriter())
            {
                using (writer.SetNamespace("Sample"))
                {
                    writer.Append($"public {new CSharpType(typeof(Uri))} Endpoint;");
                }

                Assert.That(writer.ToString(false), Does.Contain("global::System.Uri Endpoint;"));
            }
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

            Assert.That(derived.ValueNames, Does.Contain("BaseMember").And.Contain("DerivedMember"));
            Assert.That(other.ValueNames, Does.Contain("OtherMember").And.Not.Contain("DerivedMember"));
            Assert.That(missing.TypeNames, Is.Empty);
            Assert.That(missing.ValueNames, Is.Empty);
            Assert.That(index.GetCompilationHierarchyMembers("Sample.Derived").ValueNames, Is.SameAs(derived.ValueNames));
            Assert.That(index.GetCompilationHierarchyMembers("Sample.Other").ValueNames, Is.SameAs(other.ValueNames));
            Assert.That(index.GetCompilationHierarchyMembers("Sample.Missing").ValueNames, Is.SameAs(missing.ValueNames));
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
                new AttributeStatement(new CSharpType("Marker", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)).Write(writer);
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
        public void ShortensPropertyShadowedTypeInTypeOnlyPosition()
        {
            var compilation = CreateCompilation("ResourceTypeAlpha.cs");
            var resType = new CSharpType("ResourceType", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var prop = new PropertyProvider(null, MethodSignatureModifiers.Public, resType, "ResourceType", new AutoPropertyBody(false), owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [prop]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                writer.WriteProperty(prop);
            }

            Assert.That(writer.ToString(false), Does.Contain("public ResourceType ResourceType"));
            Assert.That(writer.ToString(false), Does.Not.Contain("global::Alpha.ResourceType"));
        }

        [Test]
        public void ShortensPropertyShadowedTypeInDeclarationAndGenericMethodArgs()
        {
            var compilation = CreateCompilation("SystemDataAlpha.cs");
            var sysDataType = new CSharpType("SystemData", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var prop = new PropertyProvider(null, MethodSignatureModifiers.Public, sysDataType, "SystemData", new AutoPropertyBody(false), owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [prop]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);

            using var writer = new CodeWriter();
            writer.SetTypeProvider(provider);
            using (writer.SetNamespace("Sample"))
            {
                new DeclarationExpression(sysDataType, "systemData").Write(writer);
                writer.WriteLine();
                writer.WriteTypeArguments([sysDataType]);
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("SystemData systemData"));
            Assert.That(output, Does.Contain("<SystemData>"));
            Assert.That(output, Does.Not.Contain("global::Alpha.SystemData"));
        }

        [Test]
        public void ShortensMultiNamespaceTypeWhenCollidingNamespaceIsNotImported()
        {
            var compilation = CreateCompilation("ResourceTypeAlpha.cs", "ResourceTypeBeta.cs");
            var resType = new CSharpType("ResourceType", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var prop = new PropertyProvider(null, MethodSignatureModifiers.Public, resType, "Kind", new AutoPropertyBody(false), owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [prop]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);
            var output = new TypeProviderWriter(provider).Write().Content;

            Assert.That(output, Does.Contain("using Alpha;"));
            Assert.That(output, Does.Not.Contain("using Beta;"));
            Assert.That(output, Does.Contain("public ResourceType Kind"));
            Assert.That(output, Does.Not.Contain("global::Alpha.ResourceType"));
        }

        [Test]
        public void RetriesAndKeepsGlobalWhenLaterTypeImportsCollidingNamespace()
        {
            var compilation = CreateCompilation("ConflictAlpha.cs", "ConflictBetaWithOther.cs");
            var conflictType = new CSharpType("Conflict", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var otherType = new CSharpType("Other", "Beta", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var prop1 = new PropertyProvider(null, MethodSignatureModifiers.Public, conflictType, "First", new AutoPropertyBody(false), owner);
            var prop2 = new PropertyProvider(null, MethodSignatureModifiers.Public, otherType, "Second", new AutoPropertyBody(false), owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [prop1, prop2]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);
            var output = new TypeProviderWriter(provider).Write().Content;

            Assert.That(output, Does.Contain("using Alpha;"));
            Assert.That(output, Does.Contain("using Beta;"));
            Assert.That(output, Does.Contain("public global::Alpha.Conflict First"));
            Assert.That(output, Does.Contain("public Other Second"));
        }

        [Test]
        public void ShortensAttributeWhenNonAttributeSameNameClassExists()
        {
            var compilation = CreateCompilation("JsonConverterAlpha.cs");
            PreWriteNamespaceShortener.PrepareForGeneration(compilation, Array.Empty<TypeProvider>());

            using var writer = new CodeWriter();
            using (writer.SetNamespace("Sample"))
            {
                new AttributeStatement(new CSharpType("JsonConverter", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false)).Write(writer);
            }

            Assert.That(writer.ToString(false), Does.Contain("[JsonConverter]"));
            Assert.That(writer.ToString(false), Does.Not.Contain("global::Alpha.JsonConverter"));
        }

        [Test]
        public void ShortensGenericTypeEvenWhenNameMatchesNamespaceSegment()
        {
            var compilation = CreateCompilation("GenericPageableNs.cs");
            var pageableOfString = new CSharpType("Pageable", "Azure", false, false, null, [typeof(string)], true, false);
            var owner = new TestTypeProvider("PageableClient", "Payload.Pageable");

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [owner]);
            using var writer = new CodeWriter();
            writer.SetTypeProvider(owner);
            using (writer.SetNamespace("Payload.Pageable"))
            {
                writer.Append($"public {pageableOfString} GetAll();");
            }

            var output = writer.ToString(false);
            Assert.That(output, Does.Contain("public Pageable<string> GetAll();"));
            Assert.That(output, Does.Not.Contain("global::"));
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
        public void DoesNotBlockTypeNameFromCustomPartialStaticConstructor()
        {
            var compilation = CreateCompilation("CustomStaticCtorStruct.cs");
            var sym = compilation.GetTypeByMetadataName("Alpha.Models.RedactionCharacter")!;
            var customView = new NamedTypeSymbolProvider(sym, compilation);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [customView]);
            var blocked = PreWriteNamespaceShortener.Current!.CollectBlockedNames(customView);

            Assert.That(blocked.ValueNames, Does.Not.Contain("RedactionCharacter"));
            Assert.That(blocked.ValueNames, Does.Contain("EqualsSign"));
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
        public void ShortensTypeFromCloserEnclosingNamespaceOverOuterEnclosingNamespace()
        {
            var compilation = CreateCompilation("WirePathOuter.cs", "WirePathInner.cs");
            var targetAttr = new CSharpType("WirePathAttribute", "Azure.PostgreSql.FlexibleServers", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("AdminModel", "Azure.PostgreSql.FlexibleServers.Models");
            var prop = new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), "Name", new AutoPropertyBody(false), owner, attributes: [new AttributeStatement(targetAttr)]);
            var provider = new TestTypeProvider("AdminModel", "Azure.PostgreSql.FlexibleServers.Models", properties: [prop]);

            PreWriteNamespaceShortener.PrepareForGeneration(compilation, [provider]);
            var output = new TypeProviderWriter(provider).Write().Content;

            Assert.That(output, Does.Contain("[WirePathAttribute]"));
            Assert.That(output, Does.Not.Contain("global::Azure.PostgreSql.FlexibleServers.WirePathAttribute"));
        }

        [Test]
        public async Task RoslynSimplificationOutputMatchesWithPreWriteShorteningOnAndOff()
        {
            string externalSource = ReadTestData("RoslynParityExternal.cs");
            var compilation = CreateCompilation("RoslynParityExternal.cs");
            var widgetType = new CSharpType("UniqueWidget", "Alpha", false, false, null, Array.Empty<CSharpType>(), true, false);
            var conflictType = new CSharpType("Conflict", "Beta", false, false, null, Array.Empty<CSharpType>(), true, false);
            var gammaItemType = new CSharpType("GammaItem", "Gamma", false, false, null, Array.Empty<CSharpType>(), true, false);
            var owner = new TestTypeProvider("SampleModel", "Sample");
            var prop1 = new PropertyProvider(null, MethodSignatureModifiers.Public, widgetType, "Widget", new AutoPropertyBody(false), owner);
            var prop2 = new PropertyProvider(null, MethodSignatureModifiers.Public, conflictType, "Item", new AutoPropertyBody(false), owner);
            var prop3 = new PropertyProvider(null, MethodSignatureModifiers.Public, gammaItemType, "Other", new AutoPropertyBody(false), owner);
            var provider = new TestTypeProvider("SampleModel", "Sample", properties: [prop1, prop2, prop3]);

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
