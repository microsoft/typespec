// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class InheritanceTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C : global::Example.D {} }", "global::Example.D", "D")]
    [TestCase("namespace Example { public interface I {} public class C : global::Example.I {} }", "global::Example.I", "I")]
    [TestCase("namespace Example { public interface I {} public interface J : global::Example.I {} }", "global::Example.I", "I")]
    [TestCase("namespace Example { public interface I {} public struct S : global::Example.I {} }", "global::Example.I", "I")]
    [TestCase("namespace Example { public class D {} public class C<T> where T : global::Example.D {} }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public void M<T>() where T : global::Example.D {} } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public delegate void Factory<T>() where T : global::Example.D; }", "global::Example.D", "D")]
    [TestCase("using System; namespace Example { public class C : global::System.Exception { public Action Witness; } }", "global::System.Exception", "Exception")]
    public void SupportedInheritanceTypesPreserveHierarchyAndConstraints(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [Test]
    public void GlobalNamespaceBaseAndConstraintTypesCompose()
    {
        const string source = "public class D {} public class C<T> : global::D where T : global::D {}";
        AssertRewrite(source, source.Replace("global::D", "D"));
    }

    [Test]
    public void RecordBaseTypePreservesItsHierarchy()
    {
        const string source = "namespace Example { public record D; public record C : global::Example.D; }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void MethodTypeParameterShadowRetainsConstraintQualification()
    {
        const string source = "namespace Example { public class D {} public class C { public void M<D, T>() where T : global::Example.D {} } }";
        AssertRewrite(source, source);
    }

    [Test]
    public void BaseConstructorSelectionRemainsUnchanged()
    {
        const string source = "namespace Example { public class D {} public class B { public B(D value) {} public B(object value) {} } public class C : global::Example.B { public C() : base(null) {} } }";
        AssertRewrite(source, source.Replace("global::Example.B", "B"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesHeaderImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class D {} public class C : global::Example.D {} }"
            : "using System; namespace Example { public class C : global::System.Exception { public Action Witness; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, DocumentationMode.None);
    }

    [TestCase("namespace Example { public class D {} public class C : global::Example.D {} }")]
    [TestCase("namespace Example { public class D {} public class C<T> where T : global::Example.D {} }")]
    public void AnnotatedHeaderTypeIsRetained(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var prefix = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-inheritance-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void MissingBaseTypeRetainsErrorAndSource()
    {
        const string source = "namespace Example { public class C : global::Missing.D {} }";
        AssertRewrite(source, source, expectedMissingType: true);
    }

    [Test]
    public void BaseConstraintAndOrdinaryMemberEditsCompose()
    {
        const string source = "namespace Example { public class D {} public interface I {} public class C<T> : global::Example.I where T : global::Example.D { public global::Example.D Field; public global::Example.D Property { get; set; } public global::Example.D M(global::Example.D value) => value; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D").Replace("global::Example.I", "I"));
    }

    [TestCase("namespace Example { public class D {} public class C<D, T> where T : global::Example.D {} }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C : global::Example.D {} }")]
    [TestCase("using System; namespace Example { public class C : global::System.Exception {} }")]
    [TestCase("namespace Example { public class B<T> {} public class C : global::Example.B<int> {} }")]
    [TestCase("namespace Example { public class D {} public class B { public B(D value) {} } public class C(D value) : global::Example.B(value) {} }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() { void Local<T>() where T : global::Example.D {} return null; } } }")]
    [TestCase("namespace Example { public class D {} public class C : global::Example./*keep*/D {} }")]
    [TestCase("#define X\nnamespace Example { public class D {} public class C : global::Example.D {} }")]
    public void UnsupportedOrCollidingInheritanceFormsRetainSource(string source)
    {
        AssertRewrite(source, source);
    }

    private static CSharpCompilation Compile(SyntaxTree tree)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("InheritanceFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertRewrite(string source, string expected,
        DocumentationMode documentationMode = DocumentationMode.Parse, bool expectedMissingType = false)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree);
        if (expectedMissingType)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
            var baseType = tree.GetRoot().DescendantNodes().OfType<SimpleBaseTypeSyntax>().Single();
            Assert.That(before.GetSemanticModel(tree).GetTypeInfo(baseType.Type).Type!.TypeKind, Is.EqualTo(TypeKind.Error));
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string[] Hierarchy(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}@{t.ContainingAssembly?.Identity}:{t.TypeKind}:{t.NullableAnnotation}";
            string Parameters(System.Collections.Immutable.ImmutableArray<ITypeParameterSymbol> parameters) => string.Join(";", parameters.Select(p =>
                $"{p.Name}:{p.Variance}:{p.HasReferenceTypeConstraint}:{p.HasValueTypeConstraint}:{p.HasConstructorConstraint}:{p.HasUnmanagedTypeConstraint}:{p.HasNotNullConstraint}:{string.Join(",", p.ConstraintTypes.Select(Type))}"));
            var rows = tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Select(x => model.GetDeclaredSymbol(x)!)
                .Select(t => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|base:{(t.BaseType == null ? "" : Type(t.BaseType))}|interfaces:{string.Join(",", t.Interfaces.Select(Type))}|constraints:{Parameters(t.TypeParameters)}");
            var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(x => model.GetDeclaredSymbol(x)!)
                .Select(m => $"method:{m.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|constraints:{Parameters(m.TypeParameters)}");
            var delegates = tree.GetRoot().DescendantNodes().OfType<DelegateDeclarationSyntax>().Select(x => model.GetDeclaredSymbol(x)!)
                .Select(d => $"delegate:{d.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|constraints:{Parameters(d.TypeParameters)}");
            return rows.Concat(methods).Concat(delegates).ToArray();
        }
        Assert.That(Hierarchy(before).Length, Is.GreaterThan(0));
        Assert.That(Hierarchy(after), Is.EqualTo(Hierarchy(before)));
        static string[] BaseCalls(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<ConstructorInitializerSyntax>().Select(x =>
            {
                var target = model.GetSymbolInfo(x).Symbol as IMethodSymbol;
                Assert.That(target, Is.Not.Null);
                return $"{target!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{target.ContainingAssembly.Identity}|" +
                    string.Join(";", x.ArgumentList.Arguments.Select(a =>
                    {
                        var conversion = model.GetConversion(a.Expression);
                        return $"{model.GetTypeInfo(a.Expression).ConvertedType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{conversion.Exists}:{conversion.IsIdentity}:{conversion.IsReference}";
                    }));
            }).ToArray();
        }
        Assert.That(BaseCalls(after), Is.EqualTo(BaseCalls(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(!expectedMissingType), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
