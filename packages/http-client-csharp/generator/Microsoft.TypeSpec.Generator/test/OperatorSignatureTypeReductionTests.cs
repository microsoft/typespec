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
public class OperatorSignatureTypeReductionTests
{
    [TestCase("namespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; public static C Add(C left, C right) => left + right; } }", "global::Example.C", "C", true)]
    [TestCase("namespace Example { public class D {} public class C { public static implicit operator global::Example.D(global::Example.C value) => null; public static D Convert(C value) => value; } }", "global::Example.", "", true)]
    [TestCase("namespace Example { public class D {} public class C { public static explicit operator global::Example.D(global::Example.C value) => null; public static D Convert(C value) => (D)value; } }", "global::Example.", "", true)]
    [TestCase("public class C { public static global::C operator +(global::C left, global::C right) => left; }", "global::C", "C", false)]
    public void SupportedOperatorSignaturesPreserveSelectedOperations(string source, string qualified, string shortened, bool requireSelectedUse)
    {
        AssertRewrite(source, source.Replace(qualified, shortened), requireSelectedUse);
    }

    [Test]
    public void UnaryOperatorSelectionIsPreserved()
    {
        const string source = "namespace Example { public class C { public static global::Example.C operator -(global::Example.C value) => value; public static C Negate(C value) => -value; } }";
        AssertRewrite(source, source.Replace("global::Example.C", "C"), requireSelectedUse: true);
    }

    [Test]
    public void TrueAndFalseOperatorContractsArePreserved()
    {
        const string source = "namespace Example { public class C { public static bool operator true(global::Example.C value) => true; public static bool operator false(global::Example.C value) => false; } }";
        AssertRewrite(source, source.Replace("global::Example.C", "C"));
    }

    [Test]
    public void ExplicitInterfaceOperatorImplementationIsRetained()
    {
        const string source = "namespace Example { public interface I<T> where T : I<T> { static abstract T operator +(T left, T right); } public class C : I<C> { static global::Example.C I<C>.operator +(global::Example.C left, global::Example.C right) => left; } }";
        AssertRewrite(source, source);
    }

    [Test]
    public void AnnotatedConversionReturnTypeIsRetained()
    {
        const string source = "namespace Example { public class D {} public class C { public static implicit operator global::Example.D(C value) => null; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var prefix = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-operator-signature-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesSignatureImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; } }"
            : "using System; namespace Example { public class C { public Action Witness; public static implicit operator global::System.DateTimeOffset(C value) => default; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.C", "C") : source, documentationMode: DocumentationMode.None);
    }

    [Test]
    public void MissingConversionTargetRetainsErrorAndSource()
    {
        const string source = "namespace Example { public class C { public static implicit operator global::Missing.D(C value) => null; } }";
        AssertRewrite(source, source, expectedMissingType: true);
    }

    [Test]
    public void OperatorAndOtherDeclarationEditsCompose()
    {
        const string source = "namespace Example { public class C { public global::Example.C Field; public global::Example.C Property { get; set; } public global::Example.C M(global::Example.C value) => value; public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; } }";
        AssertRewrite(source, source.Replace("global::Example.C", "C"));
    }

    [Test]
    public void ImportedConversionReturnUsesAnExistingNamespaceImport()
    {
        const string source = "using System; namespace Example { public class C { public Action Witness; public static implicit operator global::System.DateTimeOffset(C value) => default; } }";
        AssertRewrite(source, source.Replace("global::System.DateTimeOffset", "DateTimeOffset"));
    }

    [Test]
    public void CheckedAndUncheckedOperatorIdentitiesRemainDistinct()
    {
        const string source = "namespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; public static global::Example.C operator checked +(global::Example.C left, global::Example.C right) => left; public static C Add(C left, C right) => checked(left + right); } }";
        AssertRewrite(source, source.Replace("global::Example.C", "C"), requireSelectedUse: true);
    }

    [TestCase("namespace Example { public class C<T> { public static global::Example.C<T> operator +(global::Example.C<T> left, global::Example.C<T> right) => left; } }")]
    [TestCase("using C = Example.C; namespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; } }")]
    [TestCase("using System; namespace Example { public class C { public static implicit operator global::System.DateTimeOffset(C value) => default; } }")]
    [TestCase("namespace Example { public class C { public static global::Example./*keep*/C operator +(C left, C right) => left; } }")]
    [TestCase("#define X\nnamespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; } }")]
    [TestCase("namespace Example { public class D {} public class C { public D Convert(object value) => (global::Example.D)value; } }")]
    public void UnsupportedSignatureFormsAndExecutableCastsRetainSource(string source)
    {
        AssertRewrite(source, source);
    }

    private static CSharpCompilation Compile(SyntaxTree tree)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("OperatorSignatureFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertRewrite(string source, string expected, bool requireSelectedUse = false,
        DocumentationMode documentationMode = DocumentationMode.Parse, bool expectedMissingType = false)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree);
        if (expectedMissingType)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
            var conversion = tree.GetRoot().DescendantNodes().OfType<ConversionOperatorDeclarationSyntax>().Single();
            Assert.That(before.GetSemanticModel(tree).GetTypeInfo(conversion.Type).Type!.TypeKind, Is.EqualTo(TypeKind.Error));
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string Method(IMethodSymbol method)
        {
            string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}@{t.ContainingAssembly?.Identity}:{t.TypeKind}:{t.NullableAnnotation}";
            return $"{method.MethodKind}:{method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{method.ContainingAssembly.Identity}:{method.MetadataName}:{Type(method.ReturnType)}|{string.Join(",", method.Parameters.Select(p => $"{p.RefKind}:{Type(p.Type)}"))}";
        }
        static string[] Contracts(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<OperatorDeclarationSyntax>().Select(x => Method(model.GetDeclaredSymbol(x)!))
                .Concat(tree.GetRoot().DescendantNodes().OfType<ConversionOperatorDeclarationSyntax>().Select(x => Method(model.GetDeclaredSymbol(x)!))).ToArray();
        }
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        static string[] Uses(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            var binary = tree.GetRoot().DescendantNodes().OfType<BinaryExpressionSyntax>().Select(x => model.GetOperation(x)).OfType<IBinaryOperation>()
                .Where(x => x.OperatorMethod != null).Select(x => $"binary:{x.OperatorKind}:{x.IsChecked}:{Method(x.OperatorMethod!)}");
            var unary = tree.GetRoot().DescendantNodes().OfType<PrefixUnaryExpressionSyntax>().Select(x => model.GetOperation(x)).OfType<IUnaryOperation>()
                .Where(x => x.OperatorMethod != null).Select(x => $"unary:{x.OperatorKind}:{x.IsChecked}:{Method(x.OperatorMethod!)}");
            var casts = tree.GetRoot().DescendantNodes().OfType<CastExpressionSyntax>().Select(x => model.GetOperation(x)).OfType<IConversionOperation>()
                .Where(x => x.OperatorMethod != null).Select(x => "cast:" + Method(x.OperatorMethod!));
            var implicitConversions = tree.GetRoot().DescendantNodes().OfType<ArrowExpressionClauseSyntax>().Select(x => model.GetConversion(x.Expression))
                .Where(x => x.IsUserDefined).Select(x => "implicit:" + Method(x.MethodSymbol!));
            return binary.Concat(unary).Concat(casts).Concat(implicitConversions).ToArray();
        }
        if (requireSelectedUse)
        {
            Assert.That(Uses(before).Length, Is.GreaterThan(0), "Fixture must bind an operator/conversion use before reduction.");
        }
        Assert.That(Uses(after), Is.EqualTo(Uses(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(!expectedMissingType), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
