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
public class GlobalNamespaceTypeReductionTests
{
    [TestCase("public global::D Value;")]
    [TestCase("public global::D Value { get; set; }")]
    [TestCase("public global::D M(global::D value) => value;")]
    [TestCase("public C(global::D value) {}")]
    [TestCase("public delegate global::D Mapper(global::D value);")]
    [TestCase("public event global::Handler Changed;")]
    [TestCase("public event global::Handler Changed { add {} remove {} }")]
    public void DirectGlobalNamespaceTypeUsesTheSameBindingChecks(string member)
    {
        var source = $"public class D {{}} public delegate void Handler(); public class C {{ {member} }}";
        AssertRewrite(source, source.Replace("global::", ""));
    }

    [TestCase("public class D {} public class C<D> { public global::D Value; }")]
    [TestCase("public class D {} public class C { public class D {} public global::D Value; }")]
    [TestCase("using D = Other.D; namespace Other { public class D {} } public class D {} public class C { public global::D Value; }")]
    [TestCase("public class D<T> {} public class C { public global::D<int>[][] Value; }")]
    [TestCase("public class D<T> {} public class C { public global::D<int>[] Value; }")]
    [TestCase("public class D {} public class C { public global::/*keep*/D Value; }")]
    [TestCase("#define X\npublic class D {} public class C { public global::D Value; }")]
    [TestCase("using @global = Other; namespace Other { public class D {} public class C { public @global::D Value; } }")]
    public void UnsupportedOrCollidingGlobalFormsRetainOriginalSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void EscapedTypeNameInGlobalNamespaceIsPreserved()
    {
        const string source = "public class @class {} public class C { public global::@class Value; }";
        AssertRewrite(source, source.Replace("global::@class", "@class"));
    }

    [Test]
    public void GlobalNamespaceDoesNotNeedImportDiagnostics()
    {
        const string source = "public class D {} public class C { public global::D Value; }";
        AssertRewrite(source, source.Replace("global::D", "D"), DocumentationMode.None);
    }

    [Test]
    public void MultipleGlobalDeclaratorsAndSignatureRolesCompose()
    {
        const string source = "public class D {} public class C { public global::D First, Second; public global::D Property { get; set; } public global::D M(global::D value) => value; public C(global::D value) {} public delegate global::D Mapper(global::D value); }";
        AssertRewrite(source, source.Replace("global::D", "D"));
    }

    [Test]
    public void AncestorGlobalNamespaceLookupIsNotNewlyAdmitted()
    {
        const string source = "public class D {} namespace Example { public class C { public global::D Value; } }";
        AssertRewrite(source, source);
    }

    [Test]
    public void AnnotatedRootAliasQualifiedTypeIsRetained()
    {
        const string source = "public class D {} public class C { public global::D Value; }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var type = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-global-root-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(type, type.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void MissingGlobalTypeRetainsItsErrorAndSource()
    {
        const string source = "public class C { public global::Missing Value; }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var before = Compile(tree);
        Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS0400" && d.Severity == DiagnosticSeverity.Error), Is.True);
        var variable = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single();
        Assert.That(((IFieldSymbol)before.GetSemanticModel(tree).GetDeclaredSymbol(variable)!).Type.TypeKind, Is.EqualTo(TypeKind.Error));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString()));
        Assert.That(after.GetDiagnostics().Select(d => $"{d.Id}|{d.Severity}|{d.GetMessage()}"),
            Is.EqualTo(before.GetDiagnostics().Select(d => $"{d.Id}|{d.Severity}|{d.GetMessage()}")));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        Assert.That(before.Emit(a).Success, Is.False);
        Assert.That(after.Emit(b).Success, Is.False);
    }

    [Test]
    public void GlobalNamespaceMetadataTargetKeepsItsAssemblyIdentity()
    {
        var external = Compile(CSharpSyntaxTree.ParseText("public class ExternalGlobalD {}"))
            .WithAssemblyName("ExternalGlobalTarget");
        using var buffer = new MemoryStream();
        var emit = external.Emit(buffer);
        Assert.That(emit.Success, Is.True, string.Join(Environment.NewLine, emit.Diagnostics));
        var reference = MetadataReference.CreateFromImage(buffer.ToArray());
        const string source = "public class C { public global::ExternalGlobalD Value; }";
        AssertRewrite(source, source.Replace("global::ExternalGlobalD", "ExternalGlobalD"), extra: [reference]);
    }

    private static CSharpCompilation Compile(SyntaxTree tree, params MetadataReference[] extra)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("GlobalNamespaceFixture", [tree], references.Concat(extra),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertRewrite(string source, string expected, DocumentationMode documentationMode = DocumentationMode.Parse,
        params MetadataReference[] extra)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree, extra);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options), extra);
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string[] Types(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            var rows = new System.Collections.Generic.List<string>();
            void Add(string role, ITypeSymbol type) => rows.Add($"{role}|{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{type.ContainingAssembly?.Identity}|{type.TypeKind}");
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                switch (node)
                {
                    case VariableDeclaratorSyntax variable:
                        if (model.GetDeclaredSymbol(variable) is IFieldSymbol field) Add("field:" + field.Name, field.Type);
                        else if (model.GetDeclaredSymbol(variable) is IEventSymbol fieldEvent) Add("event:" + fieldEvent.Name, fieldEvent.Type);
                        break;
                    case PropertyDeclarationSyntax property:
                        var p = model.GetDeclaredSymbol(property)!; Add("property:" + p.Name, p.Type); break;
                    case EventDeclarationSyntax declaration:
                        var e = model.GetDeclaredSymbol(declaration)!; Add("event:" + e.Name, e.Type); break;
                    case MethodDeclarationSyntax method:
                        var m = model.GetDeclaredSymbol(method)!; Add("return:" + m.Name, m.ReturnType);
                        foreach (var a in m.Parameters) Add($"method:{m.Name}:{a.Ordinal}", a.Type);
                        break;
                    case ConstructorDeclarationSyntax constructor:
                        foreach (var a in model.GetDeclaredSymbol(constructor)!.Parameters) Add($"constructor:{a.Ordinal}", a.Type);
                        break;
                    case DelegateDeclarationSyntax signature:
                        var d = model.GetDeclaredSymbol(signature)!; Add("delegate-return:" + d.Name, d.DelegateInvokeMethod!.ReturnType);
                        foreach (var a in d.DelegateInvokeMethod.Parameters) Add($"delegate:{d.Name}:{a.Ordinal}", a.Type);
                        break;
                }
            }
            return rows.ToArray();
        }
        Assert.That(Types(before).Length, Is.GreaterThan(0));
        Assert.That(Types(after), Is.EqualTo(Types(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.True, string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
