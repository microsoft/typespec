// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class ImportAndBindingSafetyTests
{
    [Test]
    public void SameNamespaceMetadataTypeUsesCompilationNamespaceIdentity()
    {
        const string source = "namespace System { public class C { public global::System.DateTimeOffset Value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            "namespace System { public class C { public DateTimeOffset Value; } }");
    }

    [Test]
    public void GlobalNamespaceTypeReducesWhenNotShadowedAndRetainsWhenShadowed()
    {
        const string notShadowed = "public class Root {} public class Owner { public global::Root Value; }";
        BoundedPostReductionTestHelpers.AssertRewrite(
            notShadowed,
            "public class Root {} public class Owner { public Root Value; }");

        const string shadowed = "public class Root {} namespace Example { public class Root {} public class Owner { public global::Root Value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(shadowed, shadowed);
    }

    [TestCase("using D = Other.D; namespace Other { public class D {} } namespace Example { public class D {} public class C { public global::Example.D Value; } }")]
    [TestCase("using A; using B; namespace A { public class D {} } namespace B { public class D {} } namespace Example { public class C { public global::A.D Value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public class D {} public global::Example.D Value; } }")]
    [TestCase("global using System; namespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    [TestCase("using static System.Math; using System; namespace Example { public class C { public global::System.DateTimeOffset Value; } }")]
    public void AliasShadowingAmbiguityAndUnsupportedImportEnvironmentsRetainSource(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }

    [Test]
    public void UnicodeEscapedGlobalAliasRetainsSource()
    {
        const string source = "namespace Example { public class D {} public class C { public @glo\u0062al::Example.D Value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, verifyCleanRecompile: false);
    }

    [Test]
    public void VerbatimKeywordTypeNamePreservesAtPrefix()
    {
        const string source = "using Library; namespace Library { public class @class {} } namespace Sample { public class Owner { public global::Library.@class Value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            "using Library; namespace Library { public class @class {} } namespace Sample { public class Owner { public @class Value; } }");
    }

    [Test]
    public void DocumentationModeNoneBlocksImportBasedReduction()
    {
        const string source = "using System; namespace Example { public class C { public DateTimeOffset Witness; public global::System.DateTimeOffset Value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            source,
            documentationMode: DocumentationMode.None);
    }

    [Test]
    public void UnusedNormalImportRequiresHiddenCs8019ForActivationAndRespectsPolicyOverrides()
    {
        const string source = "using System; namespace Example { public class C { public global::System.DateTimeOffset Value; } }";
        // Default Hidden CS8019 activates for field declarations
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            "using System; namespace Example { public class C { public DateTimeOffset Value; } }");

        // Suppressed or Warning CS8019 blocks activation
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, cs8019Reporting: ReportDiagnostic.Suppress);
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, cs8019Reporting: ReportDiagnostic.Warn);
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            source,
            optionsProvider: new Cs8019PolicyProvider(ReportDiagnostic.Warn));
    }

    [Test]
    public void CrossDocumentNonGlobalAliasDoesNotBlockHybridMode()
    {
        const string primary = "using System; namespace Example { public class C { public global::System.DateTimeOffset Value; } }";
        const string otherDoc = "using Alias = System.String; namespace Other { public class Helper { public Alias Name; } }";

        // Bounded-only blocks because of compilation-wide alias scan
        BoundedPostReductionTestHelpers.AssertRewrite(
            primary,
            primary,
            allowUnusedNormalImports: false,
            additionalSource: otherDoc);

        // Hybrid mode allows cross-document non-global aliases
        BoundedPostReductionTestHelpers.AssertRewrite(
            primary,
            "using System; namespace Example { public class C { public DateTimeOffset Value; } }",
            allowUnusedNormalImports: true,
            additionalSource: otherDoc);
    }

    [Test]
    public void AnnotatedSyntaxAndInteriorTriviaRetainOriginalSpelling()
    {
        const string triviaSource = "namespace Example { public class D {} public class C { public global::Example./* keep */D Value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(triviaSource, triviaSource);

        const string plain = "namespace Example { public class D {} public class C { public global::Example.D Value; } }";
        var compilation = BoundedPostReductionTestHelpers.CreateCompilation(plain, out var tree);
        var model = compilation.GetSemanticModel(tree);
        var root = tree.GetRoot();
        var fieldType = root.DescendantNodes().OfType<FieldDeclarationSyntax>().Single().Declaration.Type;
        var annotatedRoot = root.ReplaceNode(fieldType, fieldType.WithAdditionalAnnotations(new SyntaxAnnotation("opaque")));
        var annotatedTree = annotatedRoot.SyntaxTree;
        var annotatedComp = compilation.ReplaceSyntaxTree(tree, annotatedTree);
        var reduced = BoundedPostReducer.Reduce(annotatedTree.GetRoot(), annotatedComp.GetSemanticModel(annotatedTree));
        Assert.That(reduced.ToFullString(), Is.EqualTo(plain));
    }

    [TestCase("default", Description = "Default Hidden CS8019 with combined field, generic, object creation, static receiver, and XML cref")]
    [TestCase("warn", Description = "CS8019 reported as Warning via SpecificDiagnosticOptions")]
    [TestCase("suppress", Description = "CS8019 suppressed via SpecificDiagnosticOptions")]
    [TestCase("provider-warn", Description = "CS8019 overridden via SyntaxTreeOptionsProvider")]
    public async Task NativeAndHybridProduceIdenticalTextAndDiagnosticsForUnusedImportActivation(string policy)
    {
        const string source = """
            // <auto-generated/>
            #nullable disable
            using System;
            using System.Collections.Generic;
            namespace Example
            {
                public class Dep {}
                /// <summary>See <see cref="global::System.DateTimeOffset"/> and <see cref="global::System.ArgumentNullException"/>.</summary>
                public class Host
                {
                    public global::System.DateTimeOffset Field;
                    public global::System.Collections.Generic.List<global::Example.Dep> Items { get; } =
                        new global::System.Collections.Generic.List<global::Example.Dep>();
                    public global::System.DateTimeOffset Now() => global::System.DateTimeOffset.UtcNow;
                }
            }
            """;

        var specificOptions = policy switch
        {
            "warn" => new Dictionary<string, ReportDiagnostic> { ["CS8019"] = ReportDiagnostic.Warn },
            "suppress" => new Dictionary<string, ReportDiagnostic> { ["CS8019"] = ReportDiagnostic.Suppress },
            _ => new Dictionary<string, ReportDiagnostic>()
        };
        var editorConfigWarn = policy == "provider-warn";

        var (nativeText, nativeDiags) = await RunNativeAsync(source, specificOptions, editorConfigWarn);
        var (hybridText, hybridDiags) = await RunHybridAsync(source, specificOptions, editorConfigWarn);

        Assert.That(hybridText, Is.EqualTo(nativeText));
        Assert.That(hybridDiags, Is.EqualTo(nativeDiags));
        Assert.That(hybridDiags.Any(d => d.StartsWith("CS8019:", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public async Task NativeAndHybridProduceIdenticalTextAndDiagnosticsForCrefOnlyUnusedImport()
    {
        const string source = """
            // <auto-generated/>
            using System;
            namespace Example
            {
                /// <summary>See <see cref="global::System.ArgumentNullException"/>.</summary>
                public class Host { }
            }
            """;

        var empty = new Dictionary<string, ReportDiagnostic>();
        var (nativeText, nativeDiags) = await RunNativeAsync(source, empty, editorConfigWarn: false);
        var (hybridText, hybridDiags) = await RunHybridAsync(source, empty, editorConfigWarn: false);

        Assert.That(hybridText, Is.EqualTo(nativeText));
        Assert.That(hybridDiags, Is.EqualTo(nativeDiags));
        Assert.That(hybridText, Does.Contain("cref=\"ArgumentNullException\""));
        Assert.That(hybridDiags.Any(d => d.StartsWith("CS8019:", StringComparison.Ordinal)), Is.False);
    }

    private static async Task<(string Text, string[] Diagnostics)> RunNativeAsync(
        string source,
        Dictionary<string, ReportDiagnostic> specificOptions,
        bool editorConfigWarn)
    {
        using var workspace = new AdhocWorkspace();
        var doc = CreateParityDocument(workspace, source, specificOptions, editorConfigWarn);
        var reduced = await Simplifier.ReduceAsync(doc);
        return await CaptureTextAndDiagnosticsAsync(reduced);
    }

    private static async Task<(string Text, string[] Diagnostics)> RunHybridAsync(
        string source,
        Dictionary<string, ReportDiagnostic> specificOptions,
        bool editorConfigWarn)
    {
        using var workspace = new AdhocWorkspace();
        var doc = CreateParityDocument(workspace, source, specificOptions, editorConfigWarn);
        var root = (await doc.GetSyntaxRootAsync())!;
        var model = (await doc.GetSemanticModelAsync())!;
        var prepassRoot = BoundedPostReducer.Reduce(root, model, allowUnusedNormalImports: true);
        var prepassDoc = ReferenceEquals(prepassRoot, root) ? doc : doc.WithSyntaxRoot(prepassRoot);
        var reduced = await Simplifier.ReduceAsync(prepassDoc);
        return await CaptureTextAndDiagnosticsAsync(reduced);
    }

    private static Document CreateParityDocument(
        AdhocWorkspace workspace,
        string source,
        Dictionary<string, ReportDiagnostic> specificOptions,
        bool editorConfigWarn)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
        var compilationOptions = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            specificDiagnosticOptions: specificOptions);
        var project = workspace.AddProject("ImportParity", LanguageNames.CSharp)
            .AddMetadataReferences(references)
            .WithCompilationOptions(compilationOptions)
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Parse));
        if (editorConfigWarn)
        {
            project = project.AddAnalyzerConfigDocument(
                ".editorconfig",
                SourceText.From("is_global = true\ndotnet_diagnostic.CS8019.severity = warning\n"),
                filePath: "/.editorconfig").Project;
        }
        var doc = project.AddDocument("Host.cs", SourceText.From(source), filePath: "/Host.cs");
        var root = doc.GetSyntaxRootAsync().GetAwaiter().GetResult()!;
        return doc.WithSyntaxRoot(root.WithAdditionalAnnotations(Simplifier.Annotation));
    }

    private static async Task<(string Text, string[] Diagnostics)> CaptureTextAndDiagnosticsAsync(Document doc)
    {
        var root = (await doc.GetSyntaxRootAsync())!;
        var model = (await doc.GetSemanticModelAsync())!;
        var diags = model.GetDiagnostics()
            .Select(d => $"{d.Id}:{d.Severity}:{d.IsSuppressed}:{d.Location.SourceSpan}")
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
        return (root.ToFullString(), diags);
    }

    private sealed class Cs8019PolicyProvider(ReportDiagnostic severity) : SyntaxTreeOptionsProvider
    {
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) => GeneratedKind.Unknown;
        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = severity;
            return diagnosticId == "CS8019";
        }
        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = ReportDiagnostic.Default;
            return false;
        }
    }
}
