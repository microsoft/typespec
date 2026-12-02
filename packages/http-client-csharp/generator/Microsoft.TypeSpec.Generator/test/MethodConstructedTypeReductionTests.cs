// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class MethodConstructedTypeReductionTests
{
    // Keep the exact original array/nullable method retention literals as positives.
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[] M(global::Example.D[] value) => value; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D? M(global::Example.D? value) => value; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[,] M(global::Example.D[,] value) => value; } }", "global::Example.D", "D")]
    [TestCase("public class D {} public class C { public global::D[] M(global::D[] value) => value; }", "global::D", "D")]
    [TestCase("public class D {} public class C { public global::D? M(global::D? value) => value; }", "global::D", "D")]
    [TestCase("namespace Example { public struct D {} public class C { public global::Example.D? M(global::Example.D? value) => value; } }", "global::Example.D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public global::System.Uri[] M(global::System.Uri[] value) => value; } }", "global::System.Uri", "Uri")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public global::System.Uri? M(global::System.Uri? value) => value; } }", "global::System.Uri", "Uri")]
    [TestCase("using System; namespace Example { public class C { public DateTime Witness; public global::System.DateTime? M(global::System.DateTime? value) => value; } }", "global::System.DateTime", "DateTime")]
    public void SupportedArrayAndNullableMethodSignaturesPreserveContracts(string source, string qualified, string shortened) =>
        AssertRewrite(source, source.Replace(qualified, shortened));

    [Test]
    public void RefOutInAndScopedParameterContractsAreUnchanged()
    {
        const string source = "namespace Example { public class D {} public class C { public void M(scoped ref global::Example.D[] first, out global::Example.D? second, in global::Example.D? third) { second = third; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void NullableSignatureDoesNotChangeCapturedCallArgument()
    {
        const string source = "namespace Example { public class D {} public class C { public static string Capture(global::Example.D? value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string expression = null) => expression; public static string Observe() => Capture(default(global::Example.D)); } }";
        AssertRewrite(source, source.Replace("global::Example.D? value", "D? value"), capturedText: "default(global::Example.D)");
    }

    [Test]
    public void ArraySignaturePreservesOmittedDefaultAndSelectedOverload()
    {
        const string source = "namespace Example { public class D {} public class C { public static D[] M(global::Example.D[] value = null) => value; public static object M(object value) => value; public static D[] Observe() => M(); } }";
        AssertRewrite(source, source.Replace("global::Example.D[] value", "D[] value"));
    }

    [Test]
    public void InitializerAndArrayCreationRemainOutsideSignatureSelection()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[] M(global::Example.D[] value) { return new global::Example.D[1]; } } }";
        AssertRewrite(source, source.Replace("global::Example.D[]", "D[]"));
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void ReferenceSignaturePreservesActualDeclaredAnnotationsInEveryContext(NullableContextOptions context)
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D? M(global::Example.D? value) => value; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), context: context);
    }

    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[][] M(global::Example.D[][] value) => value; } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>[] M(global::Example.D<int>[] value) => value; } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>? M(global::Example.D<int>? value) => value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D?[] M(global::Example.D?[] value) => value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[]? M(global::Example.D[]? value) => value; } }")]
    [TestCase("using System; namespace Example { public class C { public global::System.Uri[] M(global::System.Uri[] value) => value; } }")]
    [TestCase("using System; namespace Example { public class C { public global::System.Uri? M(global::System.Uri? value) => value; } }")]
    [TestCase("namespace Example { public class D {} public class C<D> { public global::Example.D[] M(global::Example.D[] value) => value; } }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public global::Example.D? M(global::Example.D? value) => value; } }")]
    [TestCase("namespace Example { public class D {} public interface I { D[] M(D[] value); } public class C : I { global::Example.D[] I.M(global::Example.D[] value) => value; } }")]
    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D[][] value) {} public D Witness; public object Anchor() => null; } }")]
    [TestCase("namespace Example { public class D {} public class D<T> {} public delegate global::Example.D<int>? Factory(global::Example.D<int>? value); public class C { public D Witness; public object Anchor() => null; } }")]
    [TestCase("namespace Example { public class D {} public class C { public void M() { global::Example.D[][] value = null; } } }")]
    public void UnsupportedConstructionsRolesAndImportsRetainSource(string source) => AssertRewrite(source, source);

    [TestCase(true)]
    [TestCase(false)]
    public void AnnotatedSignatureWrapperIsRetained(bool nullable)
    {
        var source = "namespace Example { public class D {} public class C { public " + (nullable ? "global::Example.D?" : "global::Example.D[]") + " M() => null; } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        var target = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single().ReturnType;
        var annotation = new SyntaxAnnotation("opaque-method-wrapper");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(target, target.WithAdditionalAnnotations(annotation)), tree.Options);
        compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [TestCase("[]")]
    [TestCase("?")]
    public void MissingWrapperElementRetainsActualError(string wrapper)
    {
        var source = $"namespace Example {{ public class C {{ public global::Missing.D{wrapper} M(global::Missing.D{wrapper} value) => value; }} }}";
        AssertRewrite(source, source, expectedMissingType: true);
    }

    [TestCase("[]")]
    [TestCase("?")]
    public void MethodGenericShadowRetainsBothWrapperSlots(string wrapper)
    {
        var source = $"namespace Example {{ public class D {{}} public class C {{ public global::Example.D{wrapper} M<D>(global::Example.D{wrapper} value) => value; }} }}";
        AssertRewrite(source, source);
    }

    [Test]
    public void ExplicitInterfaceNullableMethodRemainsOutsideThisSlice()
    {
        const string source = "namespace Example { public class D {} public interface I { D? M(D? value); } public class C : I { global::Example.D? I.M(global::Example.D? value) => value; } }";
        AssertRewrite(source, source);
    }

    [TestCase("[]")]
    [TestCase("?")]
    public void RefReturnRetentionDoesNotVetoIndependentParameter(string wrapper)
    {
        var source = $"namespace Example {{ public class D {{}} public class C {{ public ref global::Example.D{wrapper} M(ref global::Example.D{wrapper} value) => ref value; }} }}";
        AssertRewrite(source, source.Replace($"ref global::Example.D{wrapper} value", $"ref D{wrapper} value"));
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void NullableValueContractsArePreservedInEveryContext(NullableContextOptions context)
    {
        const string source = "namespace Example { public struct D {} public class C { public global::Example.D? M(global::Example.D? value) => value; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), context: context);
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void DocumentationModeNonePreservesWrapperImportBoundary(bool nullable, bool sameNamespace)
    {
        var wrapper = nullable ? "?" : "[]";
        var source = sameNamespace
            ? $"namespace Example {{ public class D {{}} public class C {{ public global::Example.D{wrapper} M(global::Example.D{wrapper} value) => value; }} }}"
            : $"using System; namespace Example {{ public class C {{ public Uri Witness; public global::System.Uri{wrapper} M(global::System.Uri{wrapper} value) => value; }} }}";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, documentationMode: DocumentationMode.None);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ArrayRankOrElementAnnotationRetainsWholeSignatureType(bool rank)
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[,] M() => null; } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        var array = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().Single();
        SyntaxNode target = rank ? array.RankSpecifiers.Single() : array.ElementType;
        var annotation = new SyntaxAnnotation("opaque-array-signature-child");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(target, target.WithAdditionalAnnotations(annotation)), tree.Options);
        compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void ScalarArrayAndNullableSlotsComposeAgainstOriginalMethod()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[] M(global::Example.D plain, global::Example.D[] values, global::Example.D? optional = null) => values; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase("[]")]
    [TestCase("?")]
    public void ActivatingScalarFieldDoesNotGrantMethodWrapperImportPermission(string wrapper)
    {
        var source = $"using System; namespace Example {{ public class C {{ public global::System.Uri Witness; public global::System.Uri{wrapper} M(global::System.Uri{wrapper} value) => value; }} }}";
        AssertRewrite(source, source.Replace("global::System.Uri Witness", "Uri Witness"), allowHiddenUnusedRemoval: true);
    }

    [TestCase("namespace Example { public ref struct D {} public class C { public global::Example.D[] M() => null; } }")]
    [TestCase("namespace Example { public ref struct D {} public class C { public void M(global::Example.D[] value) {} } }")]
    [TestCase("namespace Example { public ref struct D {} public class C { public global::Example.D[] M(global::Example.D[] value) => value; } }")]
    public void RefLikeArrayMethodSlotsRetainActualCompilerErrors(string source)
    {
        AssertRewrite(source, source, expectedRefLikeArray: true);
    }

    [Test]
    public void RefLikeArrayReturnDoesNotVetoLegalIndependentParameter()
    {
        const string source = "namespace Example { public ref struct D {} public class S {} public class C { public global::Example.D[] M(global::Example.S[] value) => null; } }";
        AssertRewrite(source, source.Replace("global::Example.S[] value", "S[] value"), expectedRefLikeArray: true);
    }

    private static CSharpCompilation Compile(string source, NullableContextOptions context, DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("MethodConstructedFixture", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: documentationMode))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context));
    }

    private static void AssertRewrite(string source, string expected, NullableContextOptions context = NullableContextOptions.Enable,
        string? capturedText = null, DocumentationMode documentationMode = DocumentationMode.Parse,
        bool expectedMissingType = false, bool allowHiddenUnusedRemoval = false, bool expectedRefLikeArray = false)
    {
        var before = Compile(source, context, documentationMode); var tree = before.SyntaxTrees.Single();
        if (expectedMissingType)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
            var model = before.GetSemanticModel(tree);
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var element = syntax.ReturnType switch
                {
                    ArrayTypeSyntax array => array.ElementType,
                    NullableTypeSyntax nullable => nullable.ElementType,
                    _ => throw new InvalidOperationException("Missing-type fixture must contain a method wrapper.")
                };
                Assert.That(model.GetTypeInfo(element).Type!.TypeKind, Is.EqualTo(TypeKind.Error));
            }
        }
        if (expectedRefLikeArray)
        {
            Assert.That(tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), Is.False);
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS0611" && d.Severity == DiagnosticSeverity.Error), Is.True);
            var model = before.GetSemanticModel(tree);
            Assert.That(tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().Any(a =>
                model.GetTypeInfo(a.ElementType).Type is INamedTypeSymbol { IsRefLikeType: true }), Is.True);
        }
        if (allowHiddenUnusedRemoval)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed), Is.True);
        }
        if (source != expected)
        {
            var model = before.GetSemanticModel(tree);
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var method = model.GetDeclaredSymbol(syntax)!;
                if (syntax.ReturnType is NullableTypeSyntax)
                {
                    Assert.That(method.ReturnType.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
                }
                foreach (var parameter in syntax.ParameterList.Parameters.Where(p => p.Type is NullableTypeSyntax))
                {
                    Assert.That(model.GetDeclaredSymbol(parameter)!.Type.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
                }
            }
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(result.ToFullString(), context, documentationMode);
        static string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{t.ContainingAssembly?.Identity}|{t.NullableAnnotation}" +
            (t is IArrayTypeSymbol a ? $"[rank:{a.Rank};sz:{a.IsSZArray};{Type(a.ElementType)}]" : "") +
            (t is INamedTypeSymbol n && n.TypeArguments.Length > 0 ? $"<{string.Join(",", n.TypeArguments.Select(Type))}>" : "");
        static string[] Methods(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => model.GetDeclaredSymbol(m)!)
                .Select(m => $"{m.Name}|{Type(m.ReturnType)}|{m.RefKind}|{string.Join(";", m.Parameters.Select(p => $"{p.Name}:{Type(p.Type)}:{p.RefKind}:{p.ScopedKind}:{p.HasExplicitDefaultValue}:{(p.HasExplicitDefaultValue ? p.ExplicitDefaultValue : null)}"))}").ToArray();
        }
        Assert.That(Methods(before).Length, Is.GreaterThan(0));
        Assert.That(Methods(after), Is.EqualTo(Methods(before)));
        static string[] Calls(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(n => model.GetOperation(n)).OfType<IInvocationOperation>()
                .Select(c => $"{c.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{c.TargetMethod.ContainingAssembly.Identity}|" +
                    string.Join(";", c.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.Value.ConstantValue}"))).ToArray();
        }
        if (capturedText != null)
        {
            Assert.That(Calls(before).Any(c => c.Contains(capturedText, StringComparison.Ordinal)), Is.True);
        }
        Assert.That(Calls(after), Is.EqualTo(Calls(before)));
        string[] Diagnostics(IEnumerable<Diagnostic> ds) => ds
            .Where(d => !allowHiddenUnusedRemoval || d.Id != "CS8019" || d.Severity != DiagnosticSeverity.Hidden || d.IsSuppressed)
            .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray();
        static int HiddenUnused(IEnumerable<Diagnostic> ds) => ds.Count(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
        Assert.That(HiddenUnused(after.GetDiagnostics()), Is.LessThanOrEqualTo(HiddenUnused(before.GetDiagnostics())));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(!expectedMissingType && !expectedRefLikeArray), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(HiddenUnused(bEmit.Diagnostics), Is.LessThanOrEqualTo(HiddenUnused(aEmit.Diagnostics)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
    }
}
