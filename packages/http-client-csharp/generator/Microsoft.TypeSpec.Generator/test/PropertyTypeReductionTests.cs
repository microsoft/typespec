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
public class PropertyTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D Value { get; set; } } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D Value => null; } }", "global::Example.D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness { get; set; } public global::System.Uri Value { get; set; } } }", "global::System.Uri", "Uri")]
    [TestCase("namespace Example { public class @class {} public class C { public global::Example.@class Value { get; set; } } }", "global::Example.@class", "@class")]
    public void SupportedPropertyTypeMatchesBoundTarget(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [Test]
    public void FieldAndPropertyEditsUseOneOriginalCompilationView()
    {
        const string source = "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Field; public global::System.Uri Value { get; set; } } }";
        AssertRewrite(source, source.Replace("global::System.Uri", "Uri"));
    }

    [Test]
    public void UnchangedArrayPropertyRemainsAnImportWitness()
    {
        const string source = "using System; namespace Example { public class C { public Uri[] Witness { get; set; } public global::System.Tuple<Uri>[][] Unmigrated { get; set; } public global::System.Uri Value { get; set; } } }";
        const string expected = "using System; namespace Example { public class C { public Uri[] Witness { get; set; } public global::System.Tuple<Uri>[][] Unmigrated { get; set; } public Uri Value { get; set; } } }";
        AssertRewrite(source, expected);
    }

    [TestCase("namespace Example { public class D {} public class C<D> { public global::Example.D Value { get; set; } } }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public global::Example.D Value { get; set; } } }")]
    [TestCase("using System; namespace Example { public class C { public global::System.Uri Value { get; set; } } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>[][] Value { get; set; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example./*keep*/D Value { get; set; } } }")]
    [TestCase("#define X\nnamespace Example { public class D {} public class C { public global::Example.D Value { get; set; } } }")]
    public void UnsupportedOrUnsafePropertiesRetainOriginalSource(string source)
    {
        AssertRewrite(source, source);
    }

    [TestCase("namespace Example { public class D {} public class C { public global::Example.D this[int index] => null; } }")]
    [TestCase("namespace Example { public class D {} public interface I { D Value { get; } } public class C : I { global::Example.D I.Value => null; } }")]
    public void IndexersAndExplicitInterfacePropertiesRemainOutsideThisSlice(string source)
    {
        AssertRewrite(source, source);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesExistingNamespaceAdmissionBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class D {} public class C { public global::Example.D Value { get; set; } } }"
            : "using System; namespace Example { public class C { public Uri Witness { get; set; } public global::System.Uri Value { get; set; } } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, DocumentationMode.None);
    }

    [Test]
    public void DescendantAnnotationOnPropertyTypeIsNotLost()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D Value { get; set; } } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var prefix = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-property-annotation");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    private static CSharpCompilation Compile(SyntaxTree tree)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("PropertyFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertRewrite(string source, string expected, DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree);
        var rewritten = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(rewritten.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(rewritten.ToFullString(), options));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string[] Properties(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single();
            var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>().Select(p => model.GetDeclaredSymbol(p)!)
                .Select(p => $"{p.Name}|{p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{p.Type.ContainingAssembly?.Identity}|{p.Type.TypeKind}").ToArray();
        }
        Assert.That(Properties(after), Is.EqualTo(Properties(before)));
        using var a = new MemoryStream();
        using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.True, string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
