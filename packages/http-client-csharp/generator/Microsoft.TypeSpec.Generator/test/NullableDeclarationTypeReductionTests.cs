// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests
{
    [TestFixture]
    public class NullableDeclarationTypeReductionTests
    {
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void SameNamespaceNullableFieldOrProperty(bool referenceType, bool property)
        {
            var source = $"namespace Example {{ public {(referenceType ? "class" : "struct")} D {{}} public class C {{ public global::Example.D? Value{(property ? " { get; set; }" : ";")} }} }}";
            AssertRewrite(source, source.Replace("global::Example.D", "D"));
        }

        [TestCase("class")]
        [TestCase("struct")]
        public void GlobalNamespaceNullableField(string kind)
        {
            var source = $"public {kind} D {{}} public class C {{ public global::D? Value; }}";
            AssertRewrite(source, source.Replace("global::D", "D"));
        }

        [TestCase("Uri", false)]
        [TestCase("DateTime", true)]
        public void ExistingUsedImportSupportsNullableDeclaration(string type, bool property)
        {
            var source = $"using System; namespace Example {{ public class C {{ public {type} Witness; public global::System.{type}? Value{(property ? " { get; set; }" : ";")} }} }}";
            AssertRewrite(source, source.Replace($"global::System.{type}", type));
        }

        [Test]
        public void DisabledNullableContextPreservesReferenceAnnotationWarning()
        {
            const string source = "namespace Example { public class D {} public class C { public global::Example.D? Value; } }";
            AssertRewrite(source, source.Replace("global::Example.D", "D"), nullableContext: NullableContextOptions.Disable);
        }

        [Test]
        public void NullableInitializerIsNotRewritten()
        {
            const string source = "namespace Example { public class D {} public class C { public global::Example.D? Value = new global::Example.D(); } }";
            AssertRewrite(source, source.Replace("global::Example.D? Value", "D? Value"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DocumentationModeNonePreservesImportPolicy(bool sameNamespace)
        {
            var source = sameNamespace
                ? "namespace Example { public class D {} public class C { public global::Example.D? Value; } }"
                : "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri? Value; } }";
            AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, DocumentationMode.None);
        }

        [TestCase("namespace Example { public class D {} public class C { public global::Example.D[]? Value; } }")]
        [TestCase("namespace Example { public class D {} public class C { public global::Example.D?[] Value; } }")]
        [TestCase("using System; namespace Example { public class C { public global::System.Tuple<Uri>? Value; } }")]
        [TestCase("namespace Example { public class Outer { public class D {} } public class C { public global::Example.Outer.D? Value; } }")]
        [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>? M(global::Example.D<int>? value) => value; } }")]
        [TestCase("namespace Example { public class D {} public class D<T> {} public class C { public void M() { global::Example.D<int>? value = null; } } }")]
        [TestCase("namespace Example { public class D {} public interface I { D? Value { get; } } public class C : I { global::Example.D? I.Value => null; } }")]
        [TestCase("namespace Example { public class D {} public class C<D> { public global::Example.D? Value; } }")]
        [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public global::Example.D? Value; } }")]
        [TestCase("using @global = Other; namespace Other.Example { public class D {} public class C { public @global::Example.D? Value; } }")]
        [TestCase("namespace Example { public class D {} public class C { public global::Example./* keep */D? Value; } }")]
        [TestCase("namespace Example { public class D {} public class C { public global::Example.D /* keep */ ? Value; } }")]
        public void UnsupportedNullableConstructionOrRoleIsRetained(string source) => AssertRewrite(source, source);

        [TestCase(true)]
        [TestCase(false)]
        public void WholeNullableOrElementAnnotationIsRetained(bool wholeType)
        {
            const string source = "namespace Example { public class D {} public class C { public global::Example.D? Value; } }";
            var tree = CSharpSyntaxTree.ParseText(source);
            var nullable = tree.GetRoot().DescendantNodes().OfType<NullableTypeSyntax>().Single();
            SyntaxNode target = wholeType ? nullable : nullable.ElementType;
            var annotation = new SyntaxAnnotation("opaque-nullable");
            tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(target, target.WithAdditionalAnnotations(annotation)), tree.Options);
            var compilation = Compile(tree, NullableContextOptions.Enable);
            var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
            Assert.That(result.ToFullString(), Is.EqualTo(source));
            Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
        }

        [TestCase("class")]
        [TestCase("struct")]
        public void MultipleDeclaratorsPreserveEveryNullableContract(string kind)
        {
            var source = $"namespace Example {{ public {kind} D {{}} public class C {{ public global::Example.D? First, Second; }} }}";
            AssertRewrite(source, source.Replace("global::Example.D", "D"));
        }

        [TestCase("public enum D { Zero }")]
        [TestCase("public interface D {}")]
        [TestCase("public delegate void D();")]
        public void OtherSupportedNamedLeavesPreserveNullableContracts(string declaration)
        {
            var source = $"namespace Example {{ {declaration} public class C {{ public global::Example.D? Value; }} }}";
            AssertRewrite(source, source.Replace("global::Example.D", "D"));
        }

        [TestCase(NullableContextOptions.Warnings)]
        [TestCase(NullableContextOptions.Annotations)]
        public void CompilationAnnotationAndWarningContextsArePreserved(NullableContextOptions context)
        {
            const string source = "namespace Example { public class D {} public class C { public global::Example.D? Value; } }";
            AssertRewrite(source, source.Replace("global::Example.D", "D"), nullableContext: context);
        }

        [Test]
        public void SameNamespaceMetadataUsesCanonicalNamespaceWithoutImportDiagnostics()
        {
            const string source = "namespace System { public class C { public global::System.Uri? Value; } }";
            AssertRewrite(source, source.Replace("global::System.Uri", "Uri"), DocumentationMode.None);
        }

        [Test]
        public void NullableElementDoesNotActivateAnUnusedImport()
        {
            const string source = "using System; namespace Example { public class C { public global::System.Uri? Value; } }";
            AssertRewrite(source, source);
        }

        [TestCase("namespace Example { public class D {} public class D<T> {} public class C { public D Witness; public C(global::Example.D<int>? value) {} } }")]
        [TestCase("namespace Example { public class D {} public class D<T> {} public class C { public D Witness; } public delegate global::Example.D<int>? Factory(global::Example.D<int>? value); }")]
        [TestCase("namespace Example { public delegate void Handler(); public delegate void Handler<T>(); public class C { public Handler Witness; public event global::Example.Handler<int>? Changed; } }")]
        public void OtherNullableSignatureRolesAreRetained(string source) => AssertRewrite(source, source);

        [Test]
        public void RefLikeNullableErrorIsRetainedNonVacuously()
        {
            const string source = "namespace Example { public ref struct D {} public class C { public global::Example.D? Value; } }";
            var tree = CSharpSyntaxTree.ParseText(source);
            var compilation = Compile(tree, NullableContextOptions.Enable);
            var model = compilation.GetSemanticModel(tree);
            var nullable = tree.GetRoot().DescendantNodes().OfType<NullableTypeSyntax>().Single();
            Assert.That(((INamedTypeSymbol)model.GetTypeInfo(nullable.ElementType).Type!).IsRefLikeType, Is.True);
            Assert.That(compilation.GetDiagnostics().Any(d => d.Id == "CS0306" && d.Severity == DiagnosticSeverity.Error), Is.True);
            Assert.That(BoundedPostReducer.Reduce(tree.GetRoot(), model).ToFullString(), Is.EqualTo(source));
            using var stream = new MemoryStream();
            Assert.That(compilation.Emit(stream).Success, Is.False);
        }

        [Test]
        public void MissingNullableElementRetainsActualError()
        {
            const string source = "namespace Example { public class C { public global::Missing.D? Value; } }";
            AssertRewrite(source, source, expectedMissingType: true);
        }

        private static CSharpCompilation Compile(SyntaxTree tree, NullableContextOptions nullableContext)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(p => MetadataReference.CreateFromFile(p));
            return CSharpCompilation.Create("NullableDeclarationFixture", [tree], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: nullableContext));
        }

        private static void AssertRewrite(string source, string expected, DocumentationMode documentationMode = DocumentationMode.Parse,
            NullableContextOptions nullableContext = NullableContextOptions.Enable, bool expectedMissingType = false)
        {
            var options = new CSharpParseOptions(documentationMode: documentationMode);
            var tree = CSharpSyntaxTree.ParseText(source, options);
            var before = Compile(tree, nullableContext);
            var model = before.GetSemanticModel(tree);
            if (expectedMissingType)
            {
                Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
                var nullable = tree.GetRoot().DescendantNodes().OfType<NullableTypeSyntax>().Single();
                Assert.That(model.GetTypeInfo(nullable.ElementType).Type!.TypeKind, Is.EqualTo(TypeKind.Error));
            }
            else if (source != expected)
            {
                var nullable = tree.GetRoot().DescendantNodes().OfType<NullableTypeSyntax>().First();
                // Roslyn 4.8 type-syntax queries omit the top-level nullable annotation.
                // The declaration symbol is the authority for the emitted member contract.
                var type = nullable.Parent switch
                {
                    VariableDeclarationSyntax v => ((IFieldSymbol)model.GetDeclaredSymbol(v.Variables.First())!).Type,
                    PropertyDeclarationSyntax p => model.GetDeclaredSymbol(p)!.Type,
                    _ => throw new InvalidOperationException("Positive must be a direct field/property nullable type.")
                };
                Assert.That(type.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
                if (type.IsValueType)
                {
                    Assert.That(type.OriginalDefinition.SpecialType, Is.EqualTo(SpecialType.System_Nullable_T));
                    Assert.That(((INamedTypeSymbol)type).TypeArguments.Single().IsValueType, Is.True);
                }
            }
            var result = BoundedPostReducer.Reduce(tree.GetRoot(), model);
            Assert.That(result.ToFullString(), Is.EqualTo(expected));
            var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options), nullableContext);
            static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
            Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
            static string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}@{t.ContainingAssembly?.Identity}:{t.TypeKind}:{t.NullableAnnotation}" +
                (t is INamedTypeSymbol n && n.TypeArguments.Length > 0 ? $"<arguments:{string.Join(",", n.TypeArguments.Select(Type))}>" : "") +
                (t is IArrayTypeSymbol a ? $"[rank:{a.Rank};sz:{a.IsSZArray};element:{Type(a.ElementType)}]" : "");
            static string[] Members(CSharpCompilation c)
            {
                var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
                var fields = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(x => model.GetDeclaredSymbol(x)).OfType<IFieldSymbol>()
                    .Select(f => $"field:{f.Name}|{Type(f.Type)}");
                var properties = tree.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>().Select(x => model.GetDeclaredSymbol(x)!)
                    .Select(p => $"property:{p.Name}|{Type(p.Type)}");
                var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(x => model.GetDeclaredSymbol(x)!)
                    .Select(m => $"method:{m.Name}|{Type(m.ReturnType)}|{string.Join(",", m.Parameters.Select(p => Type(p.Type)))}");
                return fields.Concat(properties).Concat(methods).ToArray();
            }
            Assert.That(Members(before).Length, Is.GreaterThan(0));
            Assert.That(Members(after), Is.EqualTo(Members(before)));
            using var a = new MemoryStream(); using var b = new MemoryStream();
            var aEmit = before.Emit(a); var bEmit = after.Emit(b);
            Assert.That(aEmit.Success, Is.EqualTo(!expectedMissingType), string.Join(Environment.NewLine, aEmit.Diagnostics));
            Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
            Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
        }
    }
}
