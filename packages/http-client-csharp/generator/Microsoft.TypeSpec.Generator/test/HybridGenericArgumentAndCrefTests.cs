// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class HybridGenericArgumentAndCrefTests
{
    [Test]
    public void OuterAndInnerGenericArgumentsShortenTogetherInOneBatch()
    {
        const string source = "using System.Collections.Generic; namespace Example { public class Cat {} public class C { public global::System.Collections.Generic.List<global::Example.Cat> Items { get; set; } = new global::System.Collections.Generic.List<global::Example.Cat>(); } }";
        var expected = source
            .Replace("global::System.Collections.Generic.List", "List")
            .Replace("global::Example.Cat", "Cat");
        AssertHybridRewrite(source, expected);
    }

    [Test]
    public void XmlTypeAndMemberCrefReferencesShortenSafely()
    {
        const string source = "using System; namespace Example { public class Cat { public string Name { get; } } public class C { /// <summary><see cref=\"global::Example.Cat\"/> and <see cref=\"global::Example.Cat.Name\"/>.</summary>\n/// <exception cref=\"global::System.ArgumentNullException\"></exception>\npublic void M() {} } }";
        var expected = source
            .Replace("global::Example.Cat", "Cat")
            .Replace("global::System.ArgumentNullException", "ArgumentNullException");
        AssertHybridRewrite(source, expected);
    }

    [Test]
    public void TopLevelTypeDocCommentCrefShortensInSameNamespace()
    {
        const string source = "namespace Example { public class Other {} /// <summary><see cref=\"global::Example.Other\"/></summary>\npublic class Cat {} }";
        AssertHybridRewrite(source, source.Replace("global::Example.Other", "Other"));
    }

    [Test]
    public void NestedConstraintErrorAndStaticTypeArgumentRetainGenericSpelling()
    {
        const string nestedError = "namespace Example { public class BadArg {} public class Outer<T> where T : struct { public class Inner {} } public class Box<T> {} public class Host { public global::Example.Box<Outer<BadArg>.Inner> Value; } }";
        const string staticArg = "namespace Example { public static class StaticHelper {} public class Box<T> {} public class Host { public global::Example.Box<StaticHelper> Value; } }";
        const string validNestedInStatic = "namespace Example { public static class StaticOuter { public class Nested {} } public class Box<T> {} public class Host { public global::Example.Box<StaticOuter.Nested> Value; } }";
        const string innerArgError = "namespace Example { public class Constrained<T> where T : class {} public class Outer<T> {} public class Host { public Outer<global::Example.Constrained<int>> Field; } }";
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        foreach (var (source, expected) in new[] { (nestedError, nestedError), (staticArg, staticArg), (innerArgError, innerArgError), (validNestedInStatic, validNestedInStatic.Replace("global::Example.Box", "Box")) })
        {
            var tree = CSharpSyntaxTree.ParseText(source);
            var compilation = CSharpCompilation.Create("GenericSoundnessFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var reduced = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree), allowUnusedNormalImports: true);
            Assert.That(reduced.ToFullString(), Is.EqualTo(expected));
        }
    }

    [Test]
    public void CapturedGenericMethodArgumentRetainsSourceText()
    {
        const string source = "using System; using System.Runtime.CompilerServices; namespace Example { public class Cat {} public class C { private static string Capture(object value, [CallerArgumentExpression(\"value\")] string text = null) => text; public static string Entry() => Capture(Array.Empty<global::Example.Cat>()); } }";
        AssertHybridRewrite(source, source);
    }

    private static void AssertHybridRewrite(string source, string expected)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var tree = CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithDocumentationMode(DocumentationMode.Diagnose));
        var compilation = CSharpCompilation.Create("HybridArgCrefFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var a = new MemoryStream();
        Assert.That(compilation.Emit(a).Success, Is.True);
        var reduced = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree), allowUnusedNormalImports: true);
        Assert.That(reduced.ToFullString(), Is.EqualTo(expected));
        var afterTree = CSharpSyntaxTree.ParseText(reduced.ToFullString(), CSharpParseOptions.Default.WithDocumentationMode(DocumentationMode.Diagnose));
        var afterCompilation = CSharpCompilation.Create("HybridArgCrefFixtureAfter", [afterTree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var b = new MemoryStream();
        Assert.That(afterCompilation.Emit(b).Success, Is.True);
    }
}
