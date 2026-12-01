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
public class ArrayDeclarationTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[] Value; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[] Value { get; set; } } }", "global::Example.D", "D")]
    [TestCase("public class D {} public class C { public global::D[] Value; }", "global::D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[,] Value; } }", "global::Example.D", "D")]
    [TestCase("namespace System { public class C { public global::System.Uri[] Value; } }", "global::System.Uri", "Uri")]
    public void SupportedArrayElementNamesPreserveTheCompleteArrayType(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [Test]
    public void NullableProjectPreservesWholeArrayAndElementAnnotations()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[] Value; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), nullableContext: NullableContextOptions.Enable);
    }

    [Test]
    public void MultidimensionalPropertyPreservesItsRank()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[,] Value { get; set; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void ArrayInitializerElementTypeAndDimensionsAreUntouched()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[] Value = new global::Example.D[1]; } }";
        AssertRewrite(source, source.Replace("global::Example.D[] Value", "D[] Value"));
    }

    [Test]
    public void MultipleArrayDeclaratorsProduceOneCoherentTypeEdit()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[] First, Second; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AnnotatedArrayOrElementIsRetained(bool wholeArray)
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[] Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var array = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().Single();
        SyntaxNode target = wholeArray ? array : array.ElementType;
        var annotation = new SyntaxAnnotation("opaque-array-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(target, target.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesArrayImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class D {} public class C { public global::Example.D[] Value; } }"
            : "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri[] Value; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, DocumentationMode.None);
    }

    [Test]
    public void MissingArrayElementTypeRetainsErrorAndSource()
    {
        const string source = "namespace Example { public class C { public global::Missing.D[] Value; } }";
        AssertRewrite(source, source, expectedMissingType: true);
    }

    [Test]
    public void PreviousUnmigratedFieldArrayFixtureBecomesAnExplicitPositive()
    {
        const string source = "using System; namespace Example { public class C { public Uri[] Witness; public global::System.Uri[] Unmigrated; public global::System.Uri Value; } }";
        AssertRewrite(source, source.Replace("global::System.Uri", "Uri"));
    }

    [Test]
    public void PreviousUnmigratedPropertyArrayFixtureBecomesAnExplicitPositive()
    {
        const string source = "using System; namespace Example { public class C { public Uri[] Witness { get; set; } public global::System.Uri[] Unmigrated { get; set; } public global::System.Uri Value { get; set; } } }";
        AssertRewrite(source, source.Replace("global::System.Uri", "Uri"));
    }

    [TestCase("namespace Example { public class D {} public class C<D> { public global::Example.D[] Value; } }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public global::Example.D[] Value; } }")]
    [TestCase("using System; namespace Example { public class C { public global::System.Uri[] Value; } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>[] Value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[][] Value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example./*keep*/D[] Value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[/*keep*/] Value; } }")]
    [TestCase("#define X\nnamespace Example { public class D {} public class C { public global::Example.D[] Value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[][] M(global::Example.D[][] value) => value; } }")]
    [TestCase("namespace Example { public class D {} public interface I { D[] Value { get; } } public class C : I { global::Example.D[] I.Value => null; } }")]
    [TestCase("using @global = Other; namespace Other.Example { public class D {} public class C { public @global::Example.D[] Value; } }")]
    public void UnsupportedArrayShapesAndRolesRetainSource(string source)
    {
        AssertRewrite(source, source);
    }

    private static CSharpCompilation Compile(SyntaxTree tree, NullableContextOptions nullableContext = NullableContextOptions.Disable)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("ArrayDeclarationFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: nullableContext));
    }

    private static void AssertRewrite(string source, string expected, DocumentationMode documentationMode = DocumentationMode.Parse,
        NullableContextOptions nullableContext = NullableContextOptions.Disable, bool expectedMissingType = false)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree, nullableContext);
        if (expectedMissingType)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
            var array = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().Single();
            Assert.That(((IArrayTypeSymbol)before.GetSemanticModel(tree).GetTypeInfo(array).Type!).ElementType.TypeKind, Is.EqualTo(TypeKind.Error));
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options), nullableContext);
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}@{t.ContainingAssembly?.Identity}:{t.TypeKind}:{t.NullableAnnotation}" +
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
