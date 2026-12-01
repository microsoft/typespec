// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class ArrayRefLikeElementRetentionTests
{
    [TestCase("public global::Example.D[] Value;")]
    [TestCase("public global::Example.D[] Value { get; set; }")]
    [TestCase("public global::Example.D[,] Value;")]
    [TestCase("public global::Example.D[,] Value { get; set; }")]
    [TestCase("public global::Example.D[] First, Second;")]
    [TestCase("public global::Example.D[] Bad; public global::Example.S[] Good;")]
    [TestCase("public global::Example.D[,] Bad { get; set; } public global::Example.S[,] Good { get; set; }")]
    public void RefLikeFieldAndPropertyArraysRetainIllegalElementSpelling(string declaration)
    {
        var source = "namespace Example { public ref struct D {} public class S {} public class C { " + declaration + " } }";
        var expected = source.Replace("global::Example.S", "S");
        var before = Compile(source); var tree = before.SyntaxTrees.Single(); var model = before.GetSemanticModel(tree);
        Assert.That(tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS0611" && d.Severity == DiagnosticSeverity.Error), Is.True);
        var invalidArrays = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>()
            .Where(a => model.GetTypeInfo(a.ElementType).Type is INamedTypeSymbol { IsRefLikeType: true }).ToArray();
        Assert.That(invalidArrays.Length, Is.GreaterThan(0));
        foreach (var syntax in invalidArrays)
        {
            Assert.That(model.GetTypeInfo(syntax).Type, Is.InstanceOf<IArrayTypeSymbol>());
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model);
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(result.ToFullString());
        Assert.That(Contracts(before).Length, Is.GreaterThan(0));
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var first = before.Emit(a); var second = after.Emit(b);
        Assert.That(first.Success, Is.False);
        Assert.That(second.Success, Is.False);
        Assert.That(first.Diagnostics.Any(d => d.Id == "CS0611" && d.Severity == DiagnosticSeverity.Error), Is.True);
        Assert.That(Diagnostics(second.Diagnostics), Is.EqualTo(Diagnostics(first.Diagnostics)));
    }

    private static CSharpCompilation Compile(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("ArrayRefLikeFixture", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static string[] Diagnostics(IEnumerable<Diagnostic> diagnostics) => diagnostics
        .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray();

    private static string[] Contracts(CSharpCompilation compilation)
    {
        var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
        static string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{t.ContainingAssembly?.Identity}|{t.NullableAnnotation}" +
            (t is IArrayTypeSymbol a ? $"[rank:{a.Rank};sz:{a.IsSZArray};element:{Type(a.ElementType)}]" : "") +
            (t is INamedTypeSymbol n ? $"[refLike:{n.IsRefLikeType}]" : "");
        var fields = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(n => model.GetDeclaredSymbol(n)).OfType<IFieldSymbol>()
            .Select(f => $"field:{f.Name}|{Type(f.Type)}");
        var properties = tree.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>().Select(n => model.GetDeclaredSymbol(n)!)
            .Select(p => $"property:{p.Name}|{Type(p.Type)}");
        return fields.Concat(properties).ToArray();
    }
}
