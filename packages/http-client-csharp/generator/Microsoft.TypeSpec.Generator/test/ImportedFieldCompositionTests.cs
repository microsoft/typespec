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

/// <summary>Remaining bounded normal-import fixture shapes and cross-field composition.</summary>
[TestFixture]
public class ImportedFieldCompositionTests
{
    private static CSharpCompilation Compile(SyntaxTree tree, params MetadataReference[] extra)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("CompositionFixture", [tree], references.Concat(extra),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Test]
    public void DateTimeOffsetFieldUsesExistingImport()
    {
        const string source = "using System; namespace Example { public class C { public DateTimeOffset Witness; public global::System.DateTimeOffset Value; } }";
        AssertEquivalentRewrite(source, source.Replace("global::System.DateTimeOffset", "DateTimeOffset"));
    }

    [Test]
    public void AmbiguousNormalImportsRetainOriginalField()
    {
        const string source = "using A; using B; namespace A { public class D {} public class X {} } namespace B { public class D {} public class Y {} } namespace Example { public class C { public X WitnessA; public Y WitnessB; public global::A.D Value; } }";
        AssertEquivalentRewrite(source, source);
    }

    [Test]
    public void NestedCompetitorRetainsOriginalImportedField()
    {
        const string source = "using System; namespace Example { public class C { public class Uri {} public Guid Witness; public global::System.Uri Value; } }";
        AssertEquivalentRewrite(source, source);
    }

    [Test]
    public void MixedUnsupportedReferenceRemainsAnImportWitness()
    {
        const string source = "using System; namespace Example { public class C { public Uri[] Witness; public global::System.Tuple<Uri>[][] Unmigrated; public global::System.Uri Value; } }";
        const string expected = "using System; namespace Example { public class C { public Uri[] Witness; public global::System.Tuple<Uri>[][] Unmigrated; public Uri Value; } }";
        AssertEquivalentRewrite(source, expected);
    }

    [Test]
    public void MultipleDeclaratorsAndMultipleEligibleFieldsCompose()
    {
        const string source = "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri First, Second; public global::System.Uri Third; } }";
        AssertEquivalentRewrite(source, source.Replace("global::System.Uri", "Uri"));
    }

    [Test]
    public void MissingMetadataRetainsOriginalErrorAndSource()
    {
        const string source = "using Missing; namespace Example { public class C { public global::Missing.D Value; } }";
        AssertEquivalentRewrite(source, source, allowErrors: true);
    }

    [Test]
    public void MissingMetadataAssertionRejectsAnAccidentallyValidFixture()
    {
        const string validSource = "namespace Example { public class D {} public class C { public D Value; } }";
        Assert.Throws<AssertionException>(() => AssertEquivalentRewrite(validSource, validSource, allowErrors: true));
    }

    [Test]
    public void ReferencedAssemblyFieldPreservesExactTargetAfterEmit()
    {
        var external = Compile(CSharpSyntaxTree.ParseText("namespace External.Models { public class D {} }"))
            .WithAssemblyName("ExternalFieldTarget");
        using var buffer = new MemoryStream();
        var emit = external.Emit(buffer);
        Assert.That(emit.Success, Is.True, string.Join(Environment.NewLine, emit.Diagnostics));
        var reference = MetadataReference.CreateFromImage(buffer.ToArray());
        const string source = "using External.Models; namespace Example { public class C { public D Witness; public global::External.Models.D Value; } }";
        AssertEquivalentRewrite(source, source.Replace("global::External.Models.D", "D"), extra: [reference]);
    }

    private static void AssertEquivalentRewrite(string source, string expected, bool allowErrors = false, params MetadataReference[] extra)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var before = Compile(tree, extra);
        if (allowErrors)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error &&
                d.Id is "CS0246" or "CS0400"), Is.True, "Missing-metadata fixture must start with a missing-name error.");
            var value = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "Value");
            Assert.That(((IFieldSymbol)before.GetSemanticModel(tree).GetDeclaredSymbol(value)!).Type.TypeKind,
                Is.EqualTo(TypeKind.Error), "Missing-metadata fixture must start with an error-typed field.");
        }
        var root = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(root.ToFullString(), Is.EqualTo(expected));
        var reparsed = CSharpSyntaxTree.ParseText(root.ToFullString());
        var after = Compile(reparsed, extra);
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x),
            Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string[] Fields(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single();
            var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(v => (IFieldSymbol)model.GetDeclaredSymbol(v)!)
                .Select(f => $"{f.Name}|{f.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{f.Type.ContainingAssembly?.Identity}|{f.Type.TypeKind}").ToArray();
        }
        Assert.That(Fields(after), Is.EqualTo(Fields(before)));
        if (!allowErrors)
        {
            using var originalAssembly = new MemoryStream();
            using var reducedAssembly = new MemoryStream();
            var originalEmit = before.Emit(originalAssembly);
            var reducedEmit = after.Emit(reducedAssembly);
            Assert.That(originalEmit.Success, Is.True, string.Join(Environment.NewLine, originalEmit.Diagnostics));
            Assert.That(reducedEmit.Success, Is.True, string.Join(Environment.NewLine, reducedEmit.Diagnostics));
            Assert.That(reducedEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x),
                Is.EqualTo(originalEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
        }
    }
}
