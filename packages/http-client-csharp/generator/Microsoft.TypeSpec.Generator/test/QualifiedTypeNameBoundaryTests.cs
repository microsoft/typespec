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
public class QualifiedTypeNameBoundaryTests
{
    [TestCase("public global::System.DateTimeOffset Value;")]
    [TestCase("public global::System.DateTimeOffset Value { get; set; }")]
    [TestCase("public global::System.DateTimeOffset M(global::System.DateTimeOffset value) => value;")]
    [TestCase("public C(global::System.DateTimeOffset value) {}")]
    [TestCase("public delegate global::System.DateTimeOffset Mapper(global::System.DateTimeOffset value);")]
    [TestCase("public event global::System.EventHandler Changed;")]
    [TestCase("public event global::System.EventHandler Changed { add {} remove {} }")]
    public void SameNamespaceMetadataTypesUseCompilationNamespaceIdentity(string member)
    {
        var source = $"namespace System {{ public class C {{ {member} }} }}";
        AssertRewrite(source, source.Replace("global::System.", ""), ReportDiagnostic.Warn);
    }

    [TestCase("public @global::Example.D Value;", ReportDiagnostic.Warn)]
    [TestCase("public @global::Example.D Value { get; set; }", ReportDiagnostic.Warn)]
    [TestCase("public @global::Example.D M(@global::Example.D value) => value;", ReportDiagnostic.Warn)]
    [TestCase("public C(@global::Example.D value) {}", ReportDiagnostic.Warn)]
    [TestCase("public delegate @global::Example.D Mapper(@global::Example.D value);", ReportDiagnostic.Warn)]
    [TestCase("public event @global::Example.Handler Changed;", ReportDiagnostic.Warn)]
    [TestCase("public event @global::Example.Handler Changed { add {} remove {} }", ReportDiagnostic.Warn)]
    [TestCase("public @global::Example.D Value;", ReportDiagnostic.Error)]
    [TestCase("public @global::Example.D Value { get; set; }", ReportDiagnostic.Error)]
    [TestCase("public @global::Example.D M(@global::Example.D value) => value;", ReportDiagnostic.Error)]
    [TestCase("public C(@global::Example.D value) {}", ReportDiagnostic.Error)]
    [TestCase("public delegate @global::Example.D Mapper(@global::Example.D value);", ReportDiagnostic.Error)]
    [TestCase("public event @global::Example.Handler Changed;", ReportDiagnostic.Error)]
    [TestCase("public event @global::Example.Handler Changed { add {} remove {} }", ReportDiagnostic.Error)]
    public void EscapedGlobalAliasIsNotTheGlobalNamespaceKeyword(string member, ReportDiagnostic reporting)
    {
        var source = $"using @global = Other; namespace Other.Example {{ public class D {{}} public delegate void Handler(); public class C {{ {member} }} }}";
        AssertRewrite(source, source, reporting, requireUsedAlias: true);
    }

    [Test]
    public void MixedSourceAndMetadataTypesInOneNamespaceCompose()
    {
        const string source = "namespace System { public class D {} public class C { public global::System.D Source; public global::System.DateTimeOffset Metadata; } }";
        AssertRewrite(source, source.Replace("global::System.", ""), ReportDiagnostic.Warn);
    }

    [Test]
    public void MetadataTypeParameterShadowStillRetainsQualification()
    {
        const string source = "namespace System { public class C<DateTimeOffset> { public global::System.DateTimeOffset Value; } }";
        AssertRewrite(source, source, ReportDiagnostic.Warn);
    }

    [Test]
    public void GenuineGlobalPrefixDoesNotUseAnUnrelatedEscapedAlias()
    {
        const string source = "using @global = Other; namespace Other.Example { public class D {} public class C { public global::Other.Example.D Value; } }";
        AssertRewrite(source, source.Replace("global::Other.Example.D", "D"), ReportDiagnostic.Warn, requireUnusedImport: true);
    }

    [Test]
    public void UnicodeEscapedGlobalAliasRetainsItsUse()
    {
        const string source = "using @glo\\u0062al = Other; namespace Other.Example { public class D {} public class C { public @glo\\u0062al::Example.D Value; } }";
        AssertRewrite(source, source, ReportDiagnostic.Error, requireUsedAlias: true);
    }

    [Test]
    public void SameNamespaceMetadataDoesNotNeedImportDiagnostics()
    {
        const string source = "namespace System { public class C { public global::System.DateTimeOffset Value; } }";
        AssertRewrite(source, source.Replace("global::System.DateTimeOffset", "DateTimeOffset"), ReportDiagnostic.Warn,
            documentationMode: DocumentationMode.None);
    }

    [Test]
    public void RedundantNamespaceImportRemainsUnchangedAndUnused()
    {
        const string source = "using System; namespace System { public class C { public global::System.DateTimeOffset Value; } }";
        AssertRewrite(source, source.Replace("global::System.DateTimeOffset", "DateTimeOffset"), ReportDiagnostic.Warn, requireUnusedImport: true);
    }

    [Test]
    public void EscapedGlobalAliasFromAnotherDocumentIsRetained()
    {
        const string source = "namespace Other.Example { public class D {} public class C { public @global::Example.D Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var alias = CSharpSyntaxTree.ParseText("global using @global = Other;");
        var before = Compile(tree, ReportDiagnostic.Error).AddSyntaxTrees(alias);
        Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019"), Is.False);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        var after = before.ReplaceSyntaxTree(tree, CSharpSyntaxTree.ParseText(result.ToFullString()));
        Assert.That(after.GetDiagnostics().Select(d => $"{d.Id}|{d.Severity}|{d.GetMessage()}"),
            Is.EqualTo(before.GetDiagnostics().Select(d => $"{d.Id}|{d.Severity}|{d.GetMessage()}")));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        Assert.That(before.Emit(a).Success, Is.True);
        Assert.That(after.Emit(b).Success, Is.True);
    }

    private static CSharpCompilation Compile(SyntaxTree tree, ReportDiagnostic reporting)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithSpecificDiagnosticOptions(new[] { new System.Collections.Generic.KeyValuePair<string, ReportDiagnostic>("CS8019", reporting) });
        return CSharpCompilation.Create("QualifiedBoundaryFixture", [tree], references, options);
    }

    private static void AssertRewrite(string source, string expected, ReportDiagnostic reporting, bool requireUsedAlias = false,
        DocumentationMode documentationMode = DocumentationMode.Parse, bool requireUnusedImport = false)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree, reporting);
        if (requireUsedAlias)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019"), Is.False, "Alias must be used before reduction.");
        }
        if (requireUnusedImport)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019"), Is.True, "Existing unused-import diagnostic must be present before reduction.");
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = before.ReplaceSyntaxTree(tree, CSharpSyntaxTree.ParseText(result.ToFullString(), options));
        static string[] Types(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            var entries = new System.Collections.Generic.List<string>();
            void Add(string role, ITypeSymbol type) => entries.Add($"{role}|{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{type.ContainingAssembly?.Identity}|{type.TypeKind}");
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                switch (node)
                {
                    case VariableDeclaratorSyntax variable:
                        switch (model.GetDeclaredSymbol(variable))
                        {
                            case IFieldSymbol field: Add("field:" + field.Name, field.Type); break;
                            case IEventSymbol fieldEvent: Add("event:" + fieldEvent.Name, fieldEvent.Type); break;
                        }
                        break;
                    case PropertyDeclarationSyntax property:
                        var p = model.GetDeclaredSymbol(property)!; Add("property:" + p.Name, p.Type); break;
                    case EventDeclarationSyntax declaration:
                        var e = model.GetDeclaredSymbol(declaration)!; Add("event:" + e.Name, e.Type); break;
                    case MethodDeclarationSyntax method:
                        var m = model.GetDeclaredSymbol(method)!; Add("return:" + m.Name, m.ReturnType);
                        foreach (var a in m.Parameters)
                        {
                            Add($"method:{m.Name}:{a.Ordinal}", a.Type);
                        }
                        break;
                    case ConstructorDeclarationSyntax constructor:
                        foreach (var a in model.GetDeclaredSymbol(constructor)!.Parameters)
                        {
                            Add($"constructor:{a.Ordinal}", a.Type);
                        }
                        break;
                    case DelegateDeclarationSyntax signature:
                        var d = model.GetDeclaredSymbol(signature)!; Add("delegate-return:" + d.Name, d.DelegateInvokeMethod!.ReturnType);
                        foreach (var a in d.DelegateInvokeMethod.Parameters)
                        {
                            Add($"delegate:{d.Name}:{a.Ordinal}", a.Type);
                        }
                        break;
                }
            }
            return entries.ToArray();
        }
        Assert.That(Types(before).Length, Is.GreaterThan(0));
        Assert.That(Types(after), Is.EqualTo(Types(before)));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.True, string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
