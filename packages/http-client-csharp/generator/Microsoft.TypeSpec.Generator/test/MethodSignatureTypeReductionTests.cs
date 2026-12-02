// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class MethodSignatureTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D M() => null; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public void M(global::Example.D value) {} } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D M(global::Example.D first, global::Example.D second) => first; } }", "global::Example.D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public global::System.Uri M(global::System.Uri value) => value; } }", "global::System.Uri", "Uri")]
    public void SupportedMemberSignatureTypesShortenWithSameBinding(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [Test]
    public void RefOutAndInParameterContractsArePreserved()
    {
        const string source = "namespace Example { public class D {} public class C { public void M(ref global::Example.D first, out global::Example.D second, in global::Example.D third) { second = first; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void ExistingOverloadSelectionAndArgumentConversionsArePreserved()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D M(global::Example.D value) => value; public object M(object value) => value; public D Call() => M(null); } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void CallerArgumentExpressionDoesNotCaptureAChangedArgument()
    {
        const string source = "namespace Example { public class D {} public class C { public static string Capture(global::Example.D value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string expression = null) => expression; public static string Observe() => Capture(new global::Example.D()); } }";
        AssertRewrite(source, source.Replace("Capture(global::Example.D value", "Capture(D value"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesSignatureImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class D {} public class C { public global::Example.D M(global::Example.D value) => value; } }"
            : "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri M(global::System.Uri value) => value; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, DocumentationMode.None);
    }

    [Test]
    public void AnnotatedSignatureTypeIsRetained()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D M() => null; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var prefix = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-method-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void FieldPropertyAndMethodEditsShareTheOriginalView()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D Field; public global::Example.D Property { get; set; } public global::Example.D M(global::Example.D value) => value; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase("namespace Example { public class D {} public class C<D> { public global::Example.D M(global::Example.D value) => value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D M<D>(global::Example.D value) => value; } }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public global::Example.D M(global::Example.D value) => value; } }")]
    [TestCase("using System; namespace Example { public class C { public global::System.Uri M(global::System.Uri value) => value; } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>[][] M(global::Example.D<int>[][] value) => value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example./*keep*/D M() => null; } }")]
    [TestCase("#define X\nnamespace Example { public class D {} public class C { public global::Example.D M(global::Example.D value) => value; } }")]
    public void UnsupportedSignatureFormsRetainOriginalSource(string source)
    {
        AssertRewrite(source, source);
    }

    [TestCase("namespace Example { public class D {} public class C { public object M() { global::Example.D Local(global::Example.D value) => value; return Local(null); } } }")]
    [TestCase("using System; namespace Example { public class D {} public class C { public Func<D, D> Factory() => global::Example.D (global::Example.D value) => value; } }")]
    [TestCase("namespace Example { public class D {} public interface I { D M(D value); } public class C : I { global::Example.D I.M(global::Example.D value) => value; } }")]
    public void LocalFunctionsLambdasAndExplicitImplementationsRemainOutsideThisSlice(string source)
    {
        AssertRewrite(source, source);
    }

    private static CSharpCompilation Compile(SyntaxTree tree)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("MethodSignatureFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertRewrite(string source, string expected, DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string[] Signatures(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single();
            var model = c.GetSemanticModel(tree);
            string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}@{t.ContainingAssembly?.Identity}:{t.TypeKind}";
            return tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => model.GetDeclaredSymbol(m)!)
                .Select(m => $"{m.Name}|{Type(m.ReturnType)}|{string.Join(",", m.Parameters.Select(p => $"{p.RefKind}:{p.ScopedKind}:{p.HasExplicitDefaultValue}:{(p.HasExplicitDefaultValue ? p.ExplicitDefaultValue : null)}:{Type(p.Type)}"))}").ToArray();
        }
        Assert.That(Signatures(after), Is.EqualTo(Signatures(before)));
        static string[] Calls(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single();
            var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(call =>
            {
                var operation = model.GetOperation(call) as IInvocationOperation;
                Assert.That(operation, Is.Not.Null);
                return $"{operation!.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{operation.TargetMethod.ContainingAssembly.Identity}|" +
                    string.Join(";", operation.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.InConversion.IsUserDefined}:{a.InConversion.MethodSymbol?.ToDisplayString()}:{a.Value.ConstantValue}"));
            }).ToArray();
        }
        Assert.That(Calls(after), Is.EqualTo(Calls(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.True, string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
