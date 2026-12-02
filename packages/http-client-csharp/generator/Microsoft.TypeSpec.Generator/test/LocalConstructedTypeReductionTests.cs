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
public class LocalConstructedTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public void M() { global::Example.D[] value = null; } } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public void M() { global::Example.D? value = null; } } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public object M() { global::Example.D[,] first = null, second = first; return second; } } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public struct D {} public class C { public object M() { global::Example.D? value = null; return value; } } }", "global::Example.D", "D")]
    [TestCase("public class D {} public class C { public object M() { global::D[] value = null; return value; } }", "global::D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public object M() { global::System.Uri[] value = null; return value; } } }", "global::System.Uri", "Uri")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public object M() { global::System.Uri? value = null; return value; } } }", "global::System.Uri", "Uri")]
    public void OrdinaryMethodLocalWrappersPreserveDeclaredContracts(string source, string qualified, string shortened) =>
        AssertRewrite(source, source.Replace(qualified, shortened));

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void LocalReferenceAndValueNullableAnnotationsArePreserved(NullableContextOptions context)
    {
        const string source = "namespace Example { public class D {} public struct S {} public class C { public object M() { global::Example.D? first = null; global::Example.S? second = null; return first; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D").Replace("global::Example.S", "S"), context);
    }

    [Test]
    public void LocalWrapperDoesNotRewriteArrayCreationOrDimensions()
    {
        const string source = "namespace Example { public class D {} public class C { public object M() { global::Example.D[] value = new global::Example.D[1]; return value; } } }";
        AssertRewrite(source, source.Replace("global::Example.D[] value", "D[] value"));
    }

    [Test]
    public void CapturedLambdaWrapperRetainsActualImplicitText()
    {
        const string source = "using System; namespace Example { public class D {} public class C { public static string Capture(Func<D[]> factory, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"factory\")] string text = null) => text; public static string Observe() => Capture(() => { global::Example.D[] value = null; return value; }); } }";
        AssertRewrite(source, source, capturedText: "global::Example.D[] value = null");
    }

    [TestCase("namespace Example { public class D {} public class C { public C() { global::Example.D[] value = null; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public object Value { get { global::Example.D? value = null; return value; } } } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() { object Local() { global::Example.D[] value = null; return value; } return Local(); } } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public object M() { global::Example.D<int>[] value = null; return value; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() { global::Example.D?[] value = null; return value; } } }")]
    [TestCase("using System; namespace Example { public class C { public object M() { global::System.Uri[] value = null; return value; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M<D>() { global::Example.D? value = null; return value; } } }")]
    public void UnsupportedLocalWrappersAndCallableOwnersRetainSource(string source) => AssertRewrite(source, source);

    [Test]
    public void JaggedLocalReplacementRetainsActualArrayElementShape()
    {
        const string source = "namespace Example { public class D {} public class C { public void M() { global::Example.D[][] value = null; } } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        var symbol = (ILocalSymbol)compilation.GetSemanticModel(tree).GetDeclaredSymbol(tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single())!;
        Assert.That(symbol.Type, Is.InstanceOf<IArrayTypeSymbol>());
        Assert.That(((IArrayTypeSymbol)symbol.Type).ElementType, Is.InstanceOf<IArrayTypeSymbol>());
        AssertRewrite(source, source);
    }

    [Test]
    public void GenericNullableLocalReplacementRetainsActualAnnotatedContract()
    {
        const string source = "namespace Example { public class D {} public class D<T> {} public class C { public void M() { global::Example.D<int>? value = null; } } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        var symbol = (ILocalSymbol)compilation.GetSemanticModel(tree).GetDeclaredSymbol(tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single())!;
        Assert.That(symbol.Type.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
        Assert.That(((INamedTypeSymbol)symbol.Type).Arity, Is.EqualTo(1));
        AssertRewrite(source, source);
    }

    [TestCase("empty")]
    [TestCase("element")]
    [TestCase("target")]
    [TestCase("secondContract")]
    public void LocalBindingProofRejectsMissingOrMismatchedContracts(string mismatch)
    {
        const string source = "namespace Example { public class D {} public class S {} public class C { public object M() { global::Example.D[] value = null; return value; } } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
        var syntax = tree.GetRoot().DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Single().Declaration;
        var actual = model.GetTypeInfo(syntax.Type).Type!;
        var declared = ((ILocalSymbol)model.GetDeclaredSymbol(syntax.Variables.Single())!).Type;
        var candidate = SyntaxFactory.ParseTypeName(mismatch == "target" ? "S[]" : "D[]");
        IReadOnlyList<ITypeSymbol> contracts = [declared];
        if (mismatch == "empty")
        {
            contracts = [];
        }
        if (mismatch == "element")
        {
            var array = (IArrayTypeSymbol)declared;
            contracts = [compilation.CreateArrayTypeSymbol(array.ElementType.WithNullableAnnotation(NullableAnnotation.Annotated), array.Rank).WithNullableAnnotation(array.NullableAnnotation)];
        }
        if (mismatch == "secondContract")
        {
            contracts = [declared, compilation.CreateArrayTypeSymbol(compilation.GetTypeByMetadataName("Example.S")!)];
        }
        Assert.That(LocalWrapperTypeBinding.AreEquivalent(syntax.Type, candidate, actual, contracts, model), Is.False);
    }

    [TestCase("[]")]
    [TestCase("?")]
    public void MissingLocalWrapperRetainsActualError(string wrapper)
    {
        var source = $"namespace Example {{ public class C {{ public object M() {{ global::Missing.D{wrapper} value = null; return value; }} }} }}";
        AssertRewrite(source, source, expectedError: "missing");
    }

    [TestCase("[]", "CS0611")]
    [TestCase("?", "CS0306")]
    public void RefLikeLocalWrapperRetainsActualError(string wrapper, string error)
    {
        var source = $"namespace Example {{ public ref struct D {{}} public class C {{ public void M() {{ global::Example.D{wrapper} value = default; }} }} }}";
        AssertRewrite(source, source, expectedError: error);
    }

    [Test]
    public void IllegalLocalDoesNotVetoLegalSibling()
    {
        const string source = "namespace Example { public ref struct D {} public class S {} public class C { public void M() { global::Example.D[] bad = null; global::Example.S[] good = null; } } }";
        AssertRewrite(source, source.Replace("global::Example.S", "S"), expectedError: "CS0611");
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void DocumentationModeNonePreservesLocalImportBoundary(bool nullable, bool sameNamespace)
    {
        var wrapper = nullable ? "?" : "[]";
        var source = sameNamespace
            ? $"namespace Example {{ public class D {{}} public class C {{ public object M() {{ global::Example.D{wrapper} value = null; return value; }} }} }}"
            : $"using System; namespace Example {{ public class C {{ public Uri Witness; public object M() {{ global::System.Uri{wrapper} value = null; return value; }} }} }}";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, documentationMode: DocumentationMode.None);
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void ArrayLocalContractsPreserveAllNullableContexts(NullableContextOptions context)
    {
        const string source = "namespace Example { public class D {} public class C { public object M() { global::Example.D[] value = null; return value; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), context);
    }

    [Test]
    public void MixedScalarArrayNullableLocalsPreserveEveryDeclarator()
    {
        const string source = "namespace Example { public class D {} public class C { public object M() { global::Example.D plain = null; global::Example.D[] first = null, second = first; global::Example.D? optional = null, other = optional; return second; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void LocalWrapperPreservesActualSelectedOverload()
    {
        const string source = "namespace Example { public class D {} public class C { private object Choose(D[] value) => value; private object Choose(object value) => value; public object M() { global::Example.D[] value = null; return Choose(value); } } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        var call = (IInvocationOperation)compilation.GetSemanticModel(tree).GetOperation(tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single())!;
        Assert.That(call.TargetMethod.Parameters[0].Type, Is.InstanceOf<IArrayTypeSymbol>());
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase("using System; namespace Example { public class D : IDisposable { public void Dispose() {} } public class C { public void M() { using global::Example.D? value = null; } } }")]
    [TestCase("using System; namespace Example { public class D {} public class C { public object M() { Func<D[]> factory = delegate { global::Example.D[] value = null; return value; }; return factory(); } } }")]
    [TestCase("namespace Example { public class D {} public class C { public void M() { D[][] values = new D[1][]; foreach (global::Example.D[] value in values) {} } } }")]
    public void DisposalAnonymousAndLoopOwnersRemainUnsupported(string source) => AssertRewrite(source, source);

    [TestCase("[]")]
    [TestCase("?")]
    public void ScalarFieldActivationDoesNotGrantLocalWrapperImportPermission(string wrapper)
    {
        var source = $"using System; namespace Example {{ public class C {{ public global::System.Uri Witness; public object M() {{ global::System.Uri{wrapper} value = null; return value; }} }} }}";
        AssertRewrite(source, source.Replace("global::System.Uri Witness", "Uri Witness"), allowHiddenUnusedRemoval: true);
    }

    private static CSharpCompilation Compile(string source, NullableContextOptions context, DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("LocalConstructedFixture", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: documentationMode))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context));
    }

    private static void AssertRewrite(string source, string expected, NullableContextOptions context = NullableContextOptions.Enable,
        string? capturedText = null, DocumentationMode documentationMode = DocumentationMode.Parse, string? expectedError = null, bool allowHiddenUnusedRemoval = false)
    {
        var before = Compile(source, context, documentationMode); var tree = before.SyntaxTrees.Single(); var model = before.GetSemanticModel(tree);
        if (expectedError != null)
        {
            Assert.That(tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error &&
                (expectedError == "missing" ? d.Id is "CS0246" or "CS0400" : d.Id == expectedError)), Is.True);
            var leaves = tree.GetRoot().DescendantNodes().OfType<TypeSyntax>().Select(n => n switch
            {
                ArrayTypeSyntax array => array.ElementType,
                NullableTypeSyntax nullable => nullable.ElementType,
                _ => null
            }).Where(n => n != null).Select(n => model.GetTypeInfo(n!).Type).ToArray();
            Assert.That(leaves.Any(t => expectedError == "missing" ? t?.TypeKind == TypeKind.Error : t is INamedTypeSymbol { IsRefLikeType: true }), Is.True);
        }
        if (allowHiddenUnusedRemoval)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed), Is.True);
        }
        if (source != expected)
        {
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(v => v.Parent is VariableDeclarationSyntax { Type: NullableTypeSyntax }))
            {
                Assert.That(((ILocalSymbol)model.GetDeclaredSymbol(syntax)!).Type.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
            }
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model);
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(result.ToFullString(), context, documentationMode);
        static string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{t.ContainingAssembly?.Identity}|{t.NullableAnnotation}" +
            (t is IArrayTypeSymbol a ? $"[rank:{a.Rank};sz:{a.IsSZArray};{Type(a.ElementType)}]" : "") +
            (t is INamedTypeSymbol n && n.TypeArguments.Length > 0 ? $"<{string.Join(",", n.TypeArguments.Select(Type))}>" : "");
        static string[] Facts(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            var locals = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(n => model.GetDeclaredSymbol(n)).OfType<ILocalSymbol>()
                .Select(s => $"local:{s.Name}|{Type(s.Type)}|{s.RefKind}|{s.IsConst}");
            var calls = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(n =>
                {
                    var operation = model.GetOperation(n);
                    Assert.That(operation, Is.InstanceOf<IInvocationOperation>());
                    return (IInvocationOperation)operation!;
                })
                .Select(c => $"call:{c.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{c.TargetMethod.ContainingAssembly.Identity}|" +
                    string.Join(";", c.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.Value.ConstantValue}")));
            var creations = tree.GetRoot().DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Select(n => (IArrayCreationOperation)model.GetOperation(n)!)
                .Select(a => $"creation:{Type(a.Type!)}|{string.Join(",", a.DimensionSizes.Select(d => d.ConstantValue.ToString()))}");
            return locals.Concat(calls).Concat(creations).ToArray();
        }
        Assert.That(Facts(before).Length, Is.GreaterThan(0));
        if (capturedText != null)
        {
            Assert.That(Facts(before).Any(f => f.Contains(capturedText, StringComparison.Ordinal)), Is.True);
        }
        Assert.That(Facts(after), Is.EqualTo(Facts(before)));
        string[] Diagnostics(IEnumerable<Diagnostic> ds) => ds
            .Where(d => !allowHiddenUnusedRemoval || d.Id != "CS8019" || d.Severity != DiagnosticSeverity.Hidden || d.IsSuppressed)
            .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray();
        static int HiddenUnused(IEnumerable<Diagnostic> ds) => ds.Count(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
        Assert.That(HiddenUnused(after.GetDiagnostics()), Is.LessThanOrEqualTo(HiddenUnused(before.GetDiagnostics())));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(expectedError == null), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(HiddenUnused(bEmit.Diagnostics), Is.LessThanOrEqualTo(HiddenUnused(aEmit.Diagnostics)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
    }
}
