// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class Task02NormalImportAcceptanceTests
{
    [TestCase("using System; namespace Sample { public class Clock { public global::System.DateTimeOffset Value; } }", "global::System.DateTimeOffset", "DateTimeOffset")]
    [TestCase("using System; namespace Example { class C { public global::System.Uri Value; } }", "global::System.Uri", "Uri")]
    [TestCase("using Library; namespace Library { public class Widget {} } namespace Sample { public class Owner { public global::Library.Widget Value; } }", "global::Library.Widget", "Widget")]
    [TestCase("using Library; namespace Library { public class Widget {} namespace Nested { public class Owner { public global::Library.Widget Value; } } }", "global::Library.Widget", "Widget")]
    [TestCase("using Library; namespace Library { public class @class {} } namespace Sample { public class Owner { public global::Library.@class Value; } }", "global::Library.@class", "@class")]
    public void OriginalNormalImportPositiveNeedsNoAddedWitness(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened), requireHiddenUnused: true);
    }

    [Test]
    public void ExternalMetadataFieldNeedsNoAddedWitness()
    {
        var library = Compile("namespace External { public class Widget {} }", ReportDiagnostic.Default).WithAssemblyName("Task02External");
        using var stream = new MemoryStream();
        Assert.That(library.Emit(stream).Success, Is.True);
        var reference = MetadataReference.CreateFromImage(stream.ToArray());
        const string source = "using External; namespace Sample { public class Owner { public global::External.Widget Value; } }";
        AssertRewrite(source, source.Replace("global::External.Widget", "Widget"), requireHiddenUnused: true, extraReference: reference);
    }

    [Test]
    public void ActivatingFieldImportDoesNotAuthorizeUnmigratedMethodOrCreation()
    {
        const string source = "using System; namespace Sample { public class Owner { public global::System.Uri Value; public global::System.Uri Create() => new global::System.Uri(\"https://example.test\"); } }";
        AssertRewrite(source, source.Replace("global::System.Uri Value", "Uri Value"), requireHiddenUnused: true);
    }

    [TestCase(ReportDiagnostic.Warn, false)]
    [TestCase(ReportDiagnostic.Error, false)]
    [TestCase(ReportDiagnostic.Warn, true)]
    [TestCase(ReportDiagnostic.Error, true)]
    public void ActualProviderBackedUnusedImportDiagnosticIsPreserved(ReportDiagnostic severity, bool global)
    {
        const string source = "using System; namespace Sample { public class Owner { public global::System.DateTimeOffset Value; } }";
        AssertRewrite(source, source, provider: new ImportPolicy(severity, global), requiredUnusedSeverity:
            severity == ReportDiagnostic.Warn ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error);
    }

    [TestCase(ReportDiagnostic.Warn)]
    [TestCase(ReportDiagnostic.Error)]
    public void ActualGlobalUnusedImportDiagnosticIsPreserved(ReportDiagnostic severity)
    {
        const string source = "using System; namespace Sample { public class Owner { public global::System.DateTimeOffset Value; } }";
        AssertRewrite(source, source, reporting: severity, requiredUnusedSeverity:
            severity == ReportDiagnostic.Warn ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error);
    }

    [Test]
    public void NamespaceShadowWouldCauseActualCS0118IfShortened()
    {
        const string source = "using Library; namespace Library { public class Widget {} } namespace Sample { namespace Widget {} public class Owner { public global::Library.Widget Value; } }";
        var wrong = Compile(source.Replace("global::Library.Widget", "Widget"), ReportDiagnostic.Default);
        Assert.That(wrong.GetDiagnostics().Any(d => d.Id == "CS0118" && d.Severity == DiagnosticSeverity.Error), Is.True);
        AssertRewrite(source, source, requireHiddenUnused: true);
    }

    [TestCase("using A; using B; namespace A { public class Widget {} } namespace B { public class Widget {} } namespace Sample { public class Owner { public global::A.Widget Value; } }")]
    [TestCase("using Library; namespace Library { public class Widget {} } namespace Sample { public class Widget {} public class Owner { public global::Library.Widget Value; } }")]
    [TestCase("using Library; namespace Library { public class Widget {} } namespace Sample { public class Owner<Widget> { public global::Library.Widget Value; } }")]
    [TestCase("using Library; using Alias = Library.Widget; namespace Library { public class Widget {} } namespace Sample { public class Owner { public global::Library.Widget Value; } }")]
    [TestCase("using Library; namespace Other { using Alias = Library.Widget; } namespace Library { public class Widget {} } namespace Sample { public class Owner { public global::Library.Widget Value; } }")]
    [TestCase("using System; using static System.Math; namespace Sample { public class Owner { public global::System.DateTimeOffset Value; } }")]
    [TestCase("global using System; namespace Sample { public class Owner { public global::System.DateTimeOffset Value; } }")]
    public void ImportActivationDoesNotMaskExistingRetentionObligations(string source) => AssertRewrite(source, source);

    [TestCase("using Alias = Library.Widget; namespace Other { public class Holder { public Alias Value; } }")]
    [TestCase("namespace Other { using Alias = Library.Widget; public class Holder { public Alias Value; } }")]
    public void AliasInAnotherDocumentDoesNotAuthorizeActivation(string sharedSource)
    {
        const string source = "using Library; namespace Library { public class Widget {} } namespace Sample { public class Owner { public global::Library.Widget Value; } }";
        var before = Compile(source, ReportDiagnostic.Default).AddSyntaxTrees(CSharpSyntaxTree.ParseText(sharedSource));
        var tree = before.SyntaxTrees.First();
        Assert.That(before.SyntaxTrees.Last().GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Any(u => u.Alias != null), Is.True);
        Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && d.Location.SourceTree == tree), Is.True);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        using var stream = new MemoryStream();
        Assert.That(before.Emit(stream).Success, Is.True);
    }

    [Test]
    public void ImportInSiblingNamespaceDoesNotAuthorizeActivation()
    {
        const string source = "namespace Other { using Library; } namespace Library { public class Widget {} } namespace Sample { public class Owner { public global::Library.Widget Value; } }";
        AssertRewrite(source, source, requireHiddenUnused: true);
    }

    private sealed class ImportPolicy(ReportDiagnostic severity, bool global) : SyntaxTreeOptionsProvider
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

    private static CSharpCompilation Compile(string source, ReportDiagnostic reporting, MetadataReference? extraReference = null,
        SyntaxTreeOptionsProvider? provider = null)
    {
        IEnumerable<MetadataReference> references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        if (extraReference != null)
        {
            references = references.Append(extraReference);
        }
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithSpecificDiagnosticOptions(new[] { new KeyValuePair<string, ReportDiagnostic>("CS8019", reporting) })
            .WithSyntaxTreeOptionsProvider(provider);
        return CSharpCompilation.Create("Task02Fixture", [CSharpSyntaxTree.ParseText(source)], references, options);
    }

    private static void AssertRewrite(string source, string expected, bool requireHiddenUnused = false,
        MetadataReference? extraReference = null, ReportDiagnostic reporting = ReportDiagnostic.Default,
        SyntaxTreeOptionsProvider? provider = null, DiagnosticSeverity? requiredUnusedSeverity = null)
    {
        var before = Compile(source, reporting, extraReference, provider);
        var tree = before.SyntaxTrees.Single();
        var beforeDiagnostics = before.GetDiagnostics();
        if (requireHiddenUnused)
        {
            Assert.That(beforeDiagnostics.Any(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed), Is.True);
        }
        if (requiredUnusedSeverity.HasValue)
        {
            Assert.That(beforeDiagnostics.Any(d => d.Id == "CS8019" && d.Severity == requiredUnusedSeverity.Value && !d.IsSuppressed), Is.True);
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        Assert.That(result.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString()),
            Is.EqualTo(tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString())));
        var after = Compile(result.ToFullString(), reporting, extraReference, provider);
        // Historical Task02 permits only an unsuppressed Hidden CS8019 to disappear.
        static string[] Diagnostics(IEnumerable<Diagnostic> diagnostics) => diagnostics
            .Where(d => d.Id != "CS8019" || d.Severity != DiagnosticSeverity.Hidden || d.IsSuppressed)
            .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray();
        static int HiddenUnused(IEnumerable<Diagnostic> diagnostics) => diagnostics.Count(d =>
            d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
        var afterDiagnostics = after.GetDiagnostics();
        Assert.That(HiddenUnused(afterDiagnostics), Is.LessThanOrEqualTo(HiddenUnused(beforeDiagnostics)));
        Assert.That(Diagnostics(afterDiagnostics), Is.EqualTo(Diagnostics(beforeDiagnostics)));
        static string[] Fields(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(v => model.GetDeclaredSymbol(v)).OfType<IFieldSymbol>()
                .Select(f => $"{f.Name}|{f.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{f.Type.ContainingAssembly?.Identity}|{f.Type.NullableAnnotation}").ToArray();
        }
        Assert.That(Fields(before).Length, Is.GreaterThan(0));
        Assert.That(Fields(after), Is.EqualTo(Fields(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success));
        // Roslyn 4.8 Emit does not report unused-import diagnostics with the same
        // severity as Compilation.GetDiagnostics. Check both channels independently;
        // the actual configured warning/error above remains a required precondition.
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(HiddenUnused(bEmit.Diagnostics), Is.LessThanOrEqualTo(HiddenUnused(aEmit.Diagnostics)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
    }
}
