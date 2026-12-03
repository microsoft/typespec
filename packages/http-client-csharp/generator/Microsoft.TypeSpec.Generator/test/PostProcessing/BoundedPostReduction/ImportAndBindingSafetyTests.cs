// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
