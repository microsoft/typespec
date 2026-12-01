// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Simplification;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class ImportedFieldReductionTests
{
    private static CSharpCompilation Compile(SyntaxTree tree, ReportDiagnostic unusedImport)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithSpecificDiagnosticOptions(new[] { new System.Collections.Generic.KeyValuePair<string, ReportDiagnostic>("CS8019", unusedImport) });
        return CSharpCompilation.Create("ImportedFieldFixture", [tree], references, options);
    }

    [TestCase("using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }", "Uri")]
    [TestCase("using Models; namespace Models { public class D {} } namespace Example { public class C { public D Witness; public global::Models.D Value; } }", "D")]
    [TestCase("namespace Example { using System; public class C { public Uri Witness; public global::System.Uri Value; } }", "Uri")]
    [TestCase("using System; namespace Example { public class Uri<T> {} public class C { public Uri Witness; public global::System.Uri Value; } }", "Uri")]
    [TestCase("using System; namespace Example; public class C { public Uri Witness { get; set; } public global::System.Uri Value; }", "Uri")]
    [TestCase("using Models; namespace Models { public class @class {} } namespace Example { public class C { public @class Witness; public global::Models.@class Value; } }", "@class")]
    public void ExistingUsedNamespaceImportShortensFieldAndPreservesDiagnostics(string source, string shortName)
    {
        var (result, before, after) = Reduce(source, ReportDiagnostic.Warn);
        Assert.That(result.ToFullString(), Does.Contain($"public {shortName} Value"));
        Assert.That(after.GetDiagnostics().Select(DiagnosticKey).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(DiagnosticKey).OrderBy(x => x)));
        Assert.That(result.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString()),
            Is.EqualTo(before.SyntaxTrees.Single().GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString())));
        var originalField = FieldType(before, "Value");
        Assert.That(FieldType(after, "Value").ToDisplayString(), Is.EqualTo(originalField.ToDisplayString()));
        Assert.That(FieldType(after, "Value").ContainingAssembly.Identity, Is.EqualTo(originalField.ContainingAssembly.Identity));
    }

    [TestCase("using System; namespace Example { public class Uri {} public class C { public Uri Witness; public global::System.Uri Value; } }")]
    [TestCase("using System; namespace Example { public class C<Uri> { public Uri Witness; public global::System.Uri Value; } }")]
    [TestCase("using Uri = System.Uri; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }")]
    [TestCase("namespace Example { public class C { public global::System.Uri Value; } }")]
    public void MissingImportOrShadowedLookupRetainsField(string source)
    {
        var (result, _, _) = Reduce(source, ReportDiagnostic.Warn);
        Assert.That(result.ToFullString(), Is.EqualTo(source));
    }

    [TestCase(ReportDiagnostic.Warn)]
    [TestCase(ReportDiagnostic.Error)]
    public void UnusedImportDiagnosticMustNotDisappear(ReportDiagnostic severity)
    {
        const string source = "using System; namespace Example { public class C { public global::System.Uri Value; } }";
        var (result, before, after) = Reduce(source, severity);
        Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019"), Is.True);
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(after.GetDiagnostics().Select(DiagnosticKey).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(DiagnosticKey).OrderBy(x => x)));
    }

    [Test]
    public void DocumentationModeNoneDoesNotCreateAnImportWitness()
    {
        const string source = "using System; namespace Example { public class C { public global::System.Uri Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.None));
        var compilation = Compile(tree, ReportDiagnostic.Warn);
        Assert.That(compilation.GetDiagnostics().Any(d => d.Id == "CS8019"), Is.False,
            "Reproduction requires the actual compiler to omit unused-import diagnostics in this mode.");
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
    }

    [Test]
    public void DocumentationModeNoneStillAllowsOriginalSameNamespaceRule()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.None));
        var compilation = Compile(tree, ReportDiagnostic.Warn);
        Assert.That(BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree)).ToFullString(),
            Is.EqualTo(source.Replace("global::Example.D", "D")));
    }

    [Test]
    public void SuppressedUnusedImportDoesNotBecomeAUsedImportWitness()
    {
        const string source = "using System; namespace Example { public class C { public global::System.Uri Value; } }";
        var (result, _, _) = Reduce(source, ReportDiagnostic.Suppress);
        Assert.That(result.ToFullString(), Is.EqualTo(source));
    }

    [TestCase("using System; using static System.Math; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }")]
    [TestCase("global using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }")]
    [TestCase("extern alias Unavailable; using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }")]
    [TestCase("using System; namespace Sibling { using Models; } namespace Models { public class D {} } namespace Example { public class C { public Uri Witness; public global::Models.D Value; } }")]
    [TestCase("using System; namespace Example { namespace Uri {} public class C { public Guid Witness; public global::System.Uri Value; } }")]
    public void UnsupportedImportEnvironmentRetainsSource(string source)
    {
        Assert.That(Reduce(source, ReportDiagnostic.Warn).Result.ToFullString(), Is.EqualTo(source));
    }

    [TestCase(ReportDiagnostic.Warn, false)]
    [TestCase(ReportDiagnostic.Error, false)]
    [TestCase(ReportDiagnostic.Suppress, false)]
    [TestCase(ReportDiagnostic.Warn, true)]
    [TestCase(ReportDiagnostic.Error, true)]
    [TestCase(ReportDiagnostic.Suppress, true)]
    public void CustomTreeOrGlobalDiagnosticPoliciesRetainImportedFields(ReportDiagnostic severity, bool global)
    {
        const string source = "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var before = Compile(tree, ReportDiagnostic.Default);
        before = before.WithOptions(before.Options.WithSyntaxTreeOptionsProvider(new ImportDiagnosticPolicy(severity, global)));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
    }

    [Test]
    public void AnotherDocumentsGlobalAliasRetainsImportedField()
    {
        const string source = "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = Compile(tree, ReportDiagnostic.Warn).AddSyntaxTrees(CSharpSyntaxTree.ParseText("global using Uri = System.Uri;"));
        Assert.That(BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree)).ToFullString(), Is.EqualTo(source));
    }

    [TestCase(GeneratedKind.Unknown, true)]
    [TestCase(GeneratedKind.MarkedGenerated, false)]
    public void NeutralProviderIsAdmittedOnlyForSupportedGeneratedCodePolicy(GeneratedKind kind, bool expectedReduction)
    {
        const string source = "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = Compile(tree, ReportDiagnostic.Warn);
        compilation = compilation.WithOptions(compilation.Options.WithSyntaxTreeOptionsProvider(new NeutralImportPolicy(kind)));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree)).ToFullString();
        Assert.That(result, Is.EqualTo(expectedReduction ? source.Replace("global::System.Uri", "Uri") : source));
    }

    private sealed class NeutralImportPolicy(GeneratedKind kind) : SyntaxTreeOptionsProvider
    {
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) => kind;
        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = ReportDiagnostic.Default;
            return false;
        }
        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = ReportDiagnostic.Default;
            return false;
        }
    }

    private sealed class ImportDiagnosticPolicy(ReportDiagnostic severity, bool global) : SyntaxTreeOptionsProvider
    {
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) => GeneratedKind.Unknown;
        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = severity;
            return !global && diagnosticId == "CS8019";
        }
        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = severity;
            return global && diagnosticId == "CS8019";
        }
    }

    private static string DiagnosticKey(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}|{d.Location.GetLineSpan()}";
    private static ITypeSymbol FieldType(CSharpCompilation compilation, string name)
    {
        var tree = compilation.SyntaxTrees.Single();
        var variable = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.ValueText == name);
        return ((IFieldSymbol)compilation.GetSemanticModel(tree).GetDeclaredSymbol(variable)!).Type;
    }
    private static (SyntaxNode Result, CSharpCompilation Before, CSharpCompilation After) Reduce(string source, ReportDiagnostic unusedImport)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().WithAdditionalAnnotations(Simplifier.Annotation), tree.Options);
        var before = Compile(tree, unusedImport);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString()), unusedImport);
        return (result, before, after);
    }
}
