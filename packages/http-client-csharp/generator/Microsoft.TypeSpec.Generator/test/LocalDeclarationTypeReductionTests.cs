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
public class LocalDeclarationTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public D M() { global::Example.D value = null; return value; } } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public D M() { global::Example.D first = null, second = first; return second; } } }", "global::Example.D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public Uri M() { global::System.Uri value = null; return value; } } }", "global::System.Uri", "Uri")]
    [TestCase("public class D {} public class C { public D M() { global::D value = null; return value; } }", "global::D", "D")]
    public void SupportedOrdinaryMethodLocalTypesPreserveBinding(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [TestCase("namespace Example { public class D {} public class C<D> { public object M() { global::Example.D value = null; return value; } } }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public D M() { global::Example.D value = null; return value; } } }")]
    [TestCase("using System; namespace Example { public class C { public object M() { global::System.Uri value = null; return value; } } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public D<int> M() { global::Example.D<int> value = null; return value; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public D M() { global::Example./*keep*/D value = null; return value; } } }")]
    [TestCase("#define X\nnamespace Example { public class D {} public class C { public D M() { global::Example.D value = null; return value; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public C() { global::Example.D value = null; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public D Value { get { global::Example.D value = null; return value; } } } }")]
    [TestCase("namespace Example { public class D {} public class C { public D M() { D Local() { global::Example.D value = null; return value; } return Local(); } } }")]
    [TestCase("using System; namespace Example { public class D {} public class C { public D M() { Func<D> factory = () => { global::Example.D value = null; return value; }; return factory(); } } }")]
    [TestCase("using System; namespace Example { public class D : IDisposable { public void Dispose() {} } public class C { public void M() { using global::Example.D value = null; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public void M() { for (global::Example.D value = null; value != null;) {} } } }")]
    public void UnsupportedOrCapturedLocalTypesRetainSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void NestedOrdinaryBlockLocalIsSupported()
    {
        const string source = "namespace Example { public class D {} public class C { public D M(bool condition) { if (condition) { global::Example.D value = null; return value; } return null; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void LocalNameMatchingTypeDoesNotChangeTypeLookup()
    {
        const string source = "namespace Example { public class D {} public class C { public D M() { global::Example.D D = null; return D; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void MethodGenericShadowRetainsLocalQualification()
    {
        const string source = "namespace Example { public class D {} public class C { public object M<D>() { global::Example.D value = null; return value; } } }";
        AssertRewrite(source, source);
    }

    [Test]
    public void LocalInitializerTypeIsUntouched()
    {
        const string source = "namespace Example { public class D {} public class C { public D M() { global::Example.D value = new global::Example.D(); return value; } } }";
        AssertRewrite(source, source.Replace("global::Example.D value", "D value"));
    }

    [Test]
    public void LocalTypeShorteningPreservesOverloadSelection()
    {
        const string source = "namespace Example { public class D {} public class C { public object Accept(D value) => value; public object Accept(object value) => value; public object M() { global::Example.D value = null; return Accept(value); } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase("using System; namespace Example { public class D {} public class C { public D M() { Func<D> factory = delegate { global::Example.D value = null; return value; }; return factory(); } } }")]
    [TestCase("namespace Example { public class D {} public class C { public D M() { const global::Example.D value = null; return value; } } }")]
    [TestCase("using System; using System.Threading.Tasks; namespace Example { public class D : IAsyncDisposable { public ValueTask DisposeAsync() => default; } public class C { public async Task M() { await using global::Example.D value = null; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public void M() { D witness = null; foreach (global::Example.D value in new[] { witness }) {} } } }")]
    [TestCase("using System; namespace Example { public class D : IDisposable { public void Dispose() {} } public class C { public void M() { using (global::Example.D value = null) {} } } }")]
    public void AdditionalCallableDisposalAndLoopFormsRemainUnsupported(string source)
    {
        AssertRewrite(source, source);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesLocalImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class D {} public class C { public D M() { global::Example.D value = null; return value; } } }"
            : "using System; namespace Example { public class C { public Uri Witness; public Uri M() { global::System.Uri value = null; return value; } } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, documentationMode: DocumentationMode.None);
    }

    [Test]
    public void AnnotatedLocalTypeIsRetained()
    {
        const string source = "namespace Example { public class D {} public class C { public D M() { global::Example.D value = null; return value; } } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var prefix = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-local-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void MissingLocalTypeRetainsErrorAndSource()
    {
        const string source = "namespace Example { public class C { public object M() { global::Missing.D value = null; return value; } } }";
        AssertRewrite(source, source, expectedMissingType: true);
    }

    [Test]
    public void CallerArgumentExpressionKeepsCapturedLambdaLocalText()
    {
        const string source = "using System; namespace Example { public class D {} public class C { public static string Capture(Func<D> factory, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"factory\")] string expression = null) => expression; public static string Observe() => Capture(() => { global::Example.D value = null; return value; }); } }";
        AssertRewrite(source, source, requireCapturedConstant: true);
    }

    private static CSharpCompilation Compile(SyntaxTree tree)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("LocalDeclarationFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertRewrite(string source, string expected, bool requireCapturedConstant = false,
        DocumentationMode documentationMode = DocumentationMode.Parse, bool expectedMissingType = false)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree);
        if (expectedMissingType)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
            var variable = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single();
            Assert.That(((ILocalSymbol)before.GetSemanticModel(tree).GetDeclaredSymbol(variable)!).Type.TypeKind, Is.EqualTo(TypeKind.Error));
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string[] Locals(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(x => model.GetDeclaredSymbol(x)).OfType<ILocalSymbol>()
                .Select(l => $"{l.Name}|{l.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{l.Type.ContainingAssembly?.Identity}|{l.Type.TypeKind}|{l.Type.NullableAnnotation}|{l.RefKind}|{l.IsConst}").ToArray();
        }
        Assert.That(Locals(before).Length, Is.GreaterThan(0));
        Assert.That(Locals(after), Is.EqualTo(Locals(before)));
        static string[] Calls(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(x =>
            {
                var op = model.GetOperation(x) as IInvocationOperation;
                Assert.That(op, Is.Not.Null);
                return $"{op!.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{op.TargetMethod.ContainingAssembly.Identity}|" +
                    string.Join(";", op.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.Value.ConstantValue}"));
            }).ToArray();
        }
        if (requireCapturedConstant)
        {
            Assert.That(Calls(before).Any(c => c.Contains("global::Example.D value = null", StringComparison.Ordinal)), Is.True);
        }
        Assert.That(Calls(after), Is.EqualTo(Calls(before)));
        static string[] Creations(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Select(x =>
            {
                var op = model.GetOperation(x) as IObjectCreationOperation;
                Assert.That(op?.Constructor, Is.Not.Null);
                return $"{op!.Constructor!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{op.Constructor.ContainingAssembly.Identity}";
            }).ToArray();
        }
        Assert.That(Creations(after), Is.EqualTo(Creations(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(!expectedMissingType), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
