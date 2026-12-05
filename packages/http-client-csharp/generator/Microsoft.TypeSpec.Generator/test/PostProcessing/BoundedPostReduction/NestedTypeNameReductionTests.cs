// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class NestedTypeNameReductionTests
{
    [Test]
    public async Task NativeRoslynUsesContainingTypeQualification()
    {
        const string source = "namespace Example { public class Outer { public class Inner {} } public class C { public global::Example.Outer.Inner Value; } }";
        const string expected = "namespace Example { public class Outer { public class Inner {} } public class C { public Outer.Inner Value; } }";
        Assert.That(await RunNativeAsync(source), Is.EqualTo(expected));
    }

    [TestCase("namespace Example { public class Outer { public class Inner {} public global::Example.Outer.Inner Value; } }", "namespace Example { public class Outer { public class Inner {} public Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C { class Outer {} public global::Example.Outer.Inner Value; } }", "namespace Example { public class Outer { public class Inner {} } public class C { class Outer {} public Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Item {} public class C { class Item {} public global::Example.Item Value; } }", "namespace Example { public class Item {} public class C { class Item {} public Example.Item Value; } }")]
    [TestCase("using Example; namespace Example { public class Outer { public class Inner {} } } namespace Consumer { public class C { public global::Example.Outer.Inner Value; } }", "using Example; namespace Example { public class Outer { public class Inner {} } } namespace Consumer { public class C { public Outer.Inner Value; } }")]
    public async Task NativeSpellingCases(string source, string expected)
    {
        Assert.That(await RunNativeAsync(source), Is.EqualTo(expected));
    }

    private static async Task<string> RunNativeAsync(string source)
    {
        using var workspace = new AdhocWorkspace();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));
        var project = workspace.AddProject("Native", LanguageNames.CSharp)
            .AddMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Parse));
        var document = project.AddDocument("Host.cs", SourceText.From(source));
        var root = (await document.GetSyntaxRootAsync())!;
        var reduced = await Simplifier.ReduceAsync(document.WithSyntaxRoot(root.WithAdditionalAnnotations(Simplifier.Annotation)));
        return (await reduced.GetSyntaxRootAsync())!.ToFullString();
    }

    [TestCase("namespace Example { public class Outer { public class Inner {} public global::Example.Outer.Inner Value; } }", "namespace Example { public class Outer { public class Inner {} public Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C { class Outer {} public global::Example.Outer.Inner Value; } }", "namespace Example { public class Outer { public class Inner {} } public class C { class Outer {} public Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Item {} public class C { class Item {} public global::Example.Item Value; } }", "namespace Example { public class Item {} public class C { class Item {} public Example.Item Value; } }")]
    public void PartialNameCases(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public async Task NestedArgumentAndGenericOuterReduceTogether()
    {
        const string source = "namespace Example { public class Outer { public class Inner {} } public class Box<T> {} public class C { public global::Example.Box<global::Example.Outer.Inner> Value; } }";
        const string expected = "namespace Example { public class Outer { public class Inner {} } public class Box<T> {} public class C { public Box<Outer.Inner> Value; } }";
        Assert.That(await RunNativeAsync(source), Is.EqualTo(expected));
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase("namespace Example { [System.Obsolete] public class Outer { public class Inner {} } public class C : Outer { public global::Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C { class Inner {} public global::Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C { class Outer {} class Example {} public global::Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { private class Inner {} } public class C { public global::Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public static class Inner {} } public class C { public global::Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C<Outer> { public global::Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} public global::Example.Outer.Inner Value { get; set; } } }")]
    public async Task BoundedSpellingMatchesNativeForConflictsAndInvalidCode(string source)
    {
        var native = await RunNativeAsync(source);
        var bounded = BoundedPostReductionTestHelpers.Reduce(source);
        Assert.That(bounded, Is.EqualTo(native));
    }

    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C { public global::Example./*keep*/Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer<T> { public class Inner {} } public class C { public global::Example.Outer<int>.Inner Value; } }")]
    [TestCase("class Outer { public class Inner {} } class C { public global::Outer.Inner Value; }")]
    [TestCase("using System; namespace Example { public class Outer { public class Inner {} } public class C { public global::Example.Outer.Inner Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C { public global::Example.Outer.Inner[] Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Inner {} } public class C { public global::Example.Outer.Inner M() => null; } }")]
    public void UnprovenShapesRemainForFallback(string source)
    {
        Assert.That(BoundedPostReductionTestHelpers.Reduce(source), Is.EqualTo(source));
    }

    [Test]
    public void SourceObservedNestedTypeArgumentIsRetained()
    {
        const string source = "namespace Example { public class Outer { public class Inner {} } public class Box<T> {} public class C { public string Value => nameof(global::Example.Box<global::Example.Outer.Inner>); } }";
        Assert.That(BoundedPostReductionTestHelpers.Reduce(source), Is.EqualTo(source));
    }

    [Test]
    public void CallerArgumentExpressionRetainsNestedTypeArgument()
    {
        const string source = "namespace Example { public class Outer { public class Inner {} } public class Box<T> {} public class C { static string Observe(object value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string expression = null) => expression; public string M() => Observe(typeof(global::Example.Box<global::Example.Outer.Inner>)); } }";
        Assert.That(BoundedPostReductionTestHelpers.Reduce(source), Is.EqualTo(source));
    }

    [Test]
    public void GlobalUsingInOtherTreeRetainsNestedName()
    {
        const string source = "namespace Example { public class Outer { public class Inner {} } public class C { public global::Example.Outer.Inner Value; } }";
        Assert.That(BoundedPostReductionTestHelpers.Reduce(source, additionalSource: "global using System;"), Is.EqualTo(source));
    }

    [Test]
    public void AnnotationsOnNamesAreRetainedWithoutReduction()
    {
        const string source = "namespace Example { public class Outer { public class Inner {} } public class C { public global::Example.Outer.Inner Value; } }";
        var compilation = BoundedPostReductionTestHelpers.CreateCompilation(source, out var tree);
        var root = tree.GetRoot();
        var type = root.DescendantNodes().OfType<FieldDeclarationSyntax>().Single().Declaration.Type;
        var annotation = new SyntaxAnnotation("opaque");
        var annotatedRoot = root.ReplaceNode(type, type.WithAdditionalAnnotations(annotation));
        var annotatedTree = tree.WithRootAndOptions(annotatedRoot, tree.Options);
        var updated = compilation.ReplaceSyntaxTree(tree, annotatedTree);
        var reduced = BoundedPostReducer.Reduce(annotatedTree.GetRoot(), updated.GetSemanticModel(annotatedTree));
        Assert.That(reduced.ToFullString(), Is.EqualTo(source));
        Assert.That(reduced.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void NestedTypeCanUseContainingTypeQualification()
    {
        const string source = "namespace Example { public class Outer { public class Inner {} } public class C { public global::Example.Outer.Inner Value; } }";
        const string expected = "namespace Example { public class Outer { public class Inner {} } public class C { public Outer.Inner Value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }
}
