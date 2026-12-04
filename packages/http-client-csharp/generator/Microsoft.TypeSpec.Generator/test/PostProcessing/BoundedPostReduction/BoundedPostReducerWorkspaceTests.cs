// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class BoundedPostReducerWorkspaceTests
{
    [Test]
    public void SameTreeSemanticModelGuardThrowsOnMismatchedTree()
    {
        var compA = BoundedPostReductionTestHelpers.CreateCompilation("namespace A { public class X {} }", out var treeA);
        var compB = BoundedPostReductionTestHelpers.CreateCompilation("namespace B { public class Y {} }", out var treeB);
        var modelB = compB.GetSemanticModel(treeB);

        Assert.Throws<ArgumentException>(() => BoundedPostReducer.Reduce(treeA.GetRoot(), modelB));
    }

    [TestCase("#region R\nnamespace Example { public class D {} public class C { public global::Example.D Value; } }\n#endregion")]
    [TestCase("#pragma warning disable CS8019\nusing System;\nnamespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    [TestCase("#pragma warning disable \\u0043S8019\nusing System;\nnamespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    [TestCase("#pragma warning restore \\u0043S8019\nnamespace Example { public class D {} public class C { public global::Example.D Value; } }")]
    [TestCase("#pragma warning disable 8019\nusing System;\nnamespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    [TestCase("#pragma warning disable 8_019\nusing System;\nnamespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    [TestCase("#pragma warning disable 0x1F53\nusing System;\nnamespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    [TestCase("#pragma warning disable CS0168, \\u0043S8019\nusing System;\nnamespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    [TestCase("#nullable enable\nnamespace Example { public class D {} public class C { public global::Example.D Value; } }")]
    public void UnsupportedDirectivesRetainWholeDocument(string source)
    {
        var actual = BoundedPostReductionTestHelpers.Reduce(source);
        Assert.That(actual, Is.EqualTo(source));
    }

    [Test]
    public void EscapedPragmaSuppressesUnusedImportDiagnostic()
    {
        const string body = "using System;\nnamespace Example { public class C { public global::System.DateTimeOffset Value; } }";
        var baseline = BoundedPostReductionTestHelpers.CreateCompilation(body, out var baselineTree);
        var suppressed = BoundedPostReductionTestHelpers.CreateCompilation("#pragma warning disable \\u0043S8019\n" + body, out var suppressedTree);
        Assert.That(baseline.GetSemanticModel(baselineTree).GetDiagnostics().Any(d => d.Id == "CS8019"), Is.True);
        Assert.That(suppressed.GetSemanticModel(suppressedTree).GetDiagnostics().Any(d => d.Id == "CS8019"), Is.False);
    }

    [Test]
    public void UnrelatedPragmaStillAllowsReduction()
    {
        const string source = "#pragma warning disable CS0168\nnamespace Example { public class D {} public class C { public global::Example.D Value; } }";
        Assert.That(BoundedPostReductionTestHelpers.Reduce(source), Is.EqualTo(source.Replace("global::Example.D", "D")));
    }

    [Test]
    public void ConditionalDirectivesAreAllowed()
    {
        const string source = "#if true\nnamespace Example { public class D {} public class C { public global::Example.D Value; } }\n#endif";
        Assert.That(
            BoundedPostReductionTestHelpers.Reduce(source),
            Is.EqualTo(source.Replace("global::Example.D", "D")));
    }

    [Test]
    public void SyntaxErrorsScriptKindAndNonDllOutputRetainSource()
    {
        const string broken = "namespace Example { public class D {} public class C { public global::Example.D Value } }";
        Assert.That(BoundedPostReductionTestHelpers.Reduce(broken), Is.EqualTo(broken));

        const string valid = "namespace Example { public class D {} public class C { public global::Example.D Value; } }";
        Assert.That(
            BoundedPostReductionTestHelpers.Reduce(valid, sourceCodeKind: SourceCodeKind.Script),
            Is.EqualTo(valid));
        Assert.That(
            BoundedPostReductionTestHelpers.Reduce(valid, outputKind: OutputKind.ConsoleApplication),
            Is.EqualTo(valid));
    }

    [Test]
    public async Task WorkspaceMatchesNativeRoslynSimplifierAcrossRuleFamilies()
    {
        var source = Helpers.GetExpectedFromFile();

        var nativeText = await RunPureRoslynAsync(source);
        var workspaceText = await RunWorkspaceAsync(source);
        Assert.That(workspaceText, Is.EqualTo(nativeText));
        Assert.That(workspaceText, Does.Not.Contain("global::Sample.Dep"));
        Assert.That(workspaceText, Does.Not.Contain("global::System.DateTimeOffset"));
    }

    [Test]
    public async Task WorkspaceRespectsDisableRoslynReduceAndCustomRewriterGuards()
    {
        var source = Helpers.GetExpectedFromFile();

        var disabledText = await RunWorkspaceAsync(source, disableRoslynReduce: true);
        Assert.That(disabledText, Does.Contain("global::Sample.Dep"));

        var recordingRewriter = new RecordingRewriter();
        var customRewriterText = await RunWorkspaceAsync(source, customRewriter: recordingRewriter);
        Assert.That(recordingRewriter.SawOriginalQualifiedName, Is.True);
        Assert.That(customRewriterText, Does.Not.Contain("global::Sample.Dep"));
    }

    [Test]
    public async Task MemberRemovalInOneDocumentDoesNotAlterSimplificationOfOtherDocuments()
    {
        const string emptyNamespaceDoc = "namespace Sample.System { }";
        var consumerDoc = Helpers.GetExpectedFromFile();

        await MockHelpers.LoadMockGeneratorAsync();
        var workspace = await GeneratedCodeWorkspace.Create(false);
        await workspace.AddGeneratedFile(new CodeFile(emptyNamespaceDoc, "A.cs"));
        await workspace.AddGeneratedFile(new CodeFile(consumerDoc, "B.cs"));

        string? bText = null;
        await foreach (var (name, text) in workspace.GetGeneratedFilesAsync())
        {
            if (name == "B.cs")
            {
                bText = text;
            }
        }

        // Native per-document ProcessDocument keeps global::System.DateTime because
        // A.cs's namespace Sample.System is still present in the shared project compilation.
        Assert.That(bText, Is.Not.Null);
        Assert.That(bText, Does.Contain("global::System.DateTime"));
    }

    [Test]
    public async Task ConditionalDirectiveMatchesNativeActiveConfigurationBehavior()
    {
        var source = Helpers.GetExpectedFromFile();

        var nativeText = await RunPureRoslynAsync(source);
        var workspaceText = await RunWorkspaceAsync(source);
        Assert.That(workspaceText, Is.EqualTo(nativeText));
    }

    [Test]
    public async Task CleanPostPrepassDocumentSkipsRoslynSimplifierAndMatchesNative()
    {
        var source = Helpers.GetExpectedFromFile();

        var reducedText = BoundedPostReductionTestHelpers.Reduce(source);
        var reducedTree = CSharpSyntaxTree.ParseText(reducedText);
        Assert.That(BoundedPostReducer.NeedsRoslynSimplification(reducedTree.GetRoot()), Is.False);

        var nativeText = await RunPureRoslynAsync(source);
        var workspaceText = await RunWorkspaceAsync(source);
        Assert.That(workspaceText, Is.EqualTo(nativeText));
    }

    [TestCase("namespace Sample { public class C { public global::System.DateTime Value; } }")]
    [TestCase("namespace Sample { public class C { private int _x; public int M() => this._x; } }")]
    [TestCase("namespace Sample { public class C { public int M(int x) => (x); } }")]
    [TestCase("namespace Sample { public class C { public int M(object x) => (int)x; } }")]
    [TestCase("namespace Sample { public class C { public int M() => default(int); } }")]
    [TestCase("using System; namespace Sample { [ObsoleteAttribute] public class C { } }")]
    [TestCase("using System; namespace Sample { public class C { public Int32 X; } }")]
    [TestCase("using System; namespace Sample { public class C { public Nullable<int> X; } }")]
    [TestCase("namespace Sample { public class C { public int @value; } }")]
    [TestCase("namespace Sample { /// <summary><see cref=\"Sample.C\"/></summary>\npublic class C { } }")]
    [TestCase("namespace Sample { public class C { public (int, int) M(int x, int y) => (x: x, y: y); } }")]
    [TestCase("#nullable disable\nnamespace Sample { public class D { } public class C { public D? Value; } }")]
    [TestCase("using System; namespace Sample { public class C { public Func<int, int> F = (int x) => x; } }")]
    [TestCase("namespace Sample { public class C { public C Next; public T Echo<T>(T value) => value; public void M() { Next?.Echo<int>(1); } } }")]
    [TestCase("using System; namespace Sample { public class C { static T Id<T>(T value) => value; public Func<int, int> F = Id<int>; } }")]
    [TestCase("using Alias = Sample.Dep; namespace Sample { public class Dep {} public class C { public Dep Field; } }")]
    public void NeedsRoslynSimplificationReturnsTrueWhenReducibleSyntaxRemains(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.Parse));
        Assert.That(BoundedPostReducer.NeedsRoslynSimplification(tree.GetRoot()), Is.True);
    }

    [Test]
    public void TypeOnlyGenericDoesNotRequireRoslyn()
    {
        const string source = "using System.Collections.Generic; namespace Sample { public class C { public List<int> Field; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        Assert.That(BoundedPostReducer.NeedsRoslynSimplification(tree.GetRoot()), Is.False);
    }

    [TestCase("using System; namespace Sample { public class C { public Func<int, int> F = (int x) => x; } }")]
    [TestCase("namespace Sample { public class C { public C Next; public T Echo<T>(T value) => value; public void M() { Next?.Echo<int>(1); } } }")]
    [TestCase("using System; namespace Sample { public class C { static T Id<T>(T value) => value; public Func<int, int> F = Id<int>; } }")]
    [TestCase("using Alias = Sample.Dep; namespace Sample { public class Dep {} public class C { public global::Sample.Dep Field; } }")]
    public async Task RemainingSyntaxAndAliasesMatchNative(string source)
    {
        var nativeText = await RunPureRoslynAsync(source);
        var workspaceText = await RunWorkspaceAsync(source);
        Assert.That(workspaceText, Is.EqualTo(nativeText));
    }

    [Test]
    public async Task GlobalAliasInAnotherDocumentMatchesNative()
    {
        const string source = "namespace Sample { public class Dep {} public class C { public global::Sample.Dep Field; } }";
        const string additionalSource = "global using Alias = Sample.Dep;";
        Assert.That(BoundedPostReductionTestHelpers.Reduce(source, additionalSource: additionalSource), Is.EqualTo(source));
        var nativeText = await RunPureRoslynAsync(source, additionalSource);
        var workspaceText = await RunWorkspaceAsync(source, additionalSource: additionalSource);
        Assert.That(workspaceText, Is.EqualTo(nativeText));
    }

    [Test]
    public void DirectReduceRetainsLocalAliasSpellingForRoslyn()
    {
        const string source = "using Alias = Sample.Dep; namespace Sample { public class Dep {} public class C { public global::Sample.Dep Field; } }";
        Assert.That(BoundedPostReductionTestHelpers.Reduce(source), Is.EqualTo(source));
    }

    [Test]
    public void MemberRemoverRewriterHandlesNestedAndFileScopedNamespaces()
    {
        const string unchanged = "namespace Sample { public class C { public int Value; } }";
        var unchangedRoot = CSharpSyntaxTree.ParseText(unchanged).GetRoot();
        Assert.That(new MemberRemoverRewriter().Visit(unchangedRoot), Is.SameAs(unchangedRoot));

        const string emptyBlock = "using System; namespace Empty { namespace NestedEmpty { } }";
        var emptyBlockRoot = CSharpSyntaxTree.ParseText(emptyBlock).GetRoot();
        Assert.That(new MemberRemoverRewriter().Visit(emptyBlockRoot)?.ToFullString(), Is.EqualTo(string.Empty));

        const string fileScoped = "namespace Sample; public class C {}";
        var fileScopedRoot = CSharpSyntaxTree.ParseText(fileScoped).GetRoot();
        Assert.That(new MemberRemoverRewriter().Visit(fileScopedRoot), Is.SameAs(fileScopedRoot));

        const string emptyFileScoped = "namespace Sample;";
        var emptyFileScopedRoot = CSharpSyntaxTree.ParseText(emptyFileScoped).GetRoot();
        Assert.That(new MemberRemoverRewriter().Visit(emptyFileScopedRoot), Is.SameAs(emptyFileScopedRoot));
    }

    [Test]
    public async Task PrepassExceptionFallsBackToRoslynAndReportsWarning()
    {
        var source = Helpers.GetExpectedFromFile();

        using var output = new MemoryStream();
        using var emitter = new Emitter(output);
        var mockGenerator = await MockHelpers.LoadMockGeneratorAsync();
        mockGenerator.Setup(g => g.Emitter).Returns(emitter);

        var workspace = await GeneratedCodeWorkspace.Create(false);
        workspace.PrepassReducer = static (_, _) => throw new InvalidOperationException("Simulated prepass failure");
        await workspace.AddGeneratedFile(new CodeFile(source, "Host.cs"));

        string? workspaceText = null;
        await foreach (var (name, text) in workspace.GetGeneratedFilesAsync())
        {
            if (name == "Host.cs")
            {
                workspaceText = text;
            }
        }

        var nativeText = await RunPureRoslynAsync(source);
        Assert.That(workspaceText, Is.EqualTo(nativeText));

        var messages = Encoding.UTF8.GetString(output.ToArray());
        StringAssert.Contains("bounded-post-reduction-fallback", messages);
        StringAssert.Contains("Host.cs", messages);
        StringAssert.Contains("Simulated prepass failure", messages);
        StringAssert.Contains("\"severity\":\"warning\"", messages);
    }

    [Test]
    public async Task PrepassCancellationPropagatesWithoutFallback()
    {
        const string source = "namespace Sample { public class Dep { } public class Host { public global::Sample.Dep Field; } }";

        using var output = new MemoryStream();
        using var emitter = new Emitter(output);
        var mockGenerator = await MockHelpers.LoadMockGeneratorAsync();
        mockGenerator.Setup(g => g.Emitter).Returns(emitter);

        var workspace = await GeneratedCodeWorkspace.Create(false);
        workspace.PrepassReducer = static (_, _) => throw new OperationCanceledException("Simulated cancellation");
        await workspace.AddGeneratedFile(new CodeFile(source, "Host.cs"));

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in workspace.GetGeneratedFilesAsync())
            {
            }
        });

        var messages = Encoding.UTF8.GetString(output.ToArray());
        StringAssert.DoesNotContain("bounded-post-reduction-fallback", messages);
    }

    [Test]
    public async Task NamedTupleExpressionAndNullableReferenceUnderNullableDisableMatchNative()
    {
        var source = Helpers.GetExpectedFromFile();

        var nativeText = await RunPureRoslynAsync(source);
        var workspaceText = await RunWorkspaceAsync(source);
        Assert.That(workspaceText, Is.EqualTo(nativeText));
    }

    [TestCase("#nullable disable\nusing System; namespace Sample { public struct S {} public static class Helper { public static void Check(object x) {} } public class C { public int? Count; public S? Tag; public DateTimeOffset? When; public string @class; public void M(string text) { global::Sample.Helper.Check(text); int n = text.Length; } } }", false)]
    [TestCase("#nullable disable\nusing Sample.Nested; namespace Sample.Nested { public static class Helper { public static void Check(object x) {} } } namespace Sample { public class C { public void M(string text) { global::Sample.Nested.Helper.Check(text); } } }", false)]
    [TestCase("using System; namespace Sample { public class MyAttrAttribute : Attribute { public MyAttrAttribute(int x) {} } [MyAttr(C.Val)] public class C { public const int Val = 1; } }", true)]
    [TestCase("namespace Sample { public class C { public static void Validate() {} public void M() { C.Validate(); } } }", true)]
    [TestCase("namespace Sample { public class Base { public static void Validate() {} } public class Derived : Base { public void M() { Base.Validate(); } } }", true)]
    [TestCase("using static Sample.Helper; namespace Sample { public static class Helper { public static void Check() {} } public class C { public void M() { Helper.Check(); } } }", true)]
    [TestCase("#nullable disable\nnamespace Sample { public class D {} public class C { public D? Value; } }", true)]
    [TestCase("namespace Sample { public class C { public int @value; } }", true)]
    public async Task SemanticSkipCheckSkipsFalsePositivesAndRetainsReducibleDocs(string source, bool expectedNeedsRoslyn)
    {
        var compilation = BoundedPostReductionTestHelpers.CreateCompilation(source, out var tree);
        var model = compilation.GetSemanticModel(tree);
        BoundedPostReducer.ReduceWithSkipCheck(tree.GetRoot(), model, out var needsRoslyn);
        Assert.That(needsRoslyn, Is.EqualTo(expectedNeedsRoslyn));

        // Verify workspace output matches native Roslyn in every case.
        Assert.That(await RunWorkspaceAsync(source), Is.EqualTo(await RunPureRoslynAsync(source)));
    }

    private static async Task<string> RunPureRoslynAsync(string source, string? additionalSource = null)
    {
        using var workspace = new AdhocWorkspace();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
        var project = workspace.AddProject("PureRoslyn", LanguageNames.CSharp)
            .AddMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Parse));
        if (additionalSource is not null)
        {
            project = project.AddDocument("Additional.cs", SourceText.From(additionalSource)).Project;
        }
        var doc = project.AddDocument("Host.cs", SourceText.From(source));
        var root = (await doc.GetSyntaxRootAsync())!;
        var reduced = await Simplifier.ReduceAsync(doc.WithSyntaxRoot(root.WithAdditionalAnnotations(Simplifier.Annotation)));
        return (await reduced.GetSyntaxRootAsync())!.ToFullString();
    }

    private static async Task<string> RunWorkspaceAsync(
        string source,
        bool disableRoslynReduce = false,
        LibraryRewriter? customRewriter = null,
        string? additionalSource = null)
    {
        await MockHelpers.LoadMockGeneratorAsync(
            configuration: disableRoslynReduce ? """{"disable-roslyn-reduce": true}""" : null);
        if (customRewriter is not null)
        {
            CodeModelGenerator.Instance.AddRewriter(customRewriter);
        }

        var workspace = await GeneratedCodeWorkspace.Create(false);
        await workspace.AddGeneratedFile(new CodeFile(source, "Host.cs"));
        if (additionalSource is not null)
        {
            await workspace.AddGeneratedFile(new CodeFile(additionalSource, "Additional.cs"));
        }

        await foreach (var (name, text) in workspace.GetGeneratedFilesAsync())
        {
            if (name == "Host.cs")
            {
                return text;
            }
        }
        throw new InvalidOperationException("Host.cs was not emitted by GeneratedCodeWorkspace.");
    }

    private sealed class RecordingRewriter : LibraryRewriter
    {
        public bool SawOriginalQualifiedName { get; private set; }

        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            if (node != null && node.ToString().Contains("global::Sample.Dep", StringComparison.Ordinal))
            {
                SawOriginalQualifiedName = true;
            }
            return base.Visit(node);
        }
    }
}
