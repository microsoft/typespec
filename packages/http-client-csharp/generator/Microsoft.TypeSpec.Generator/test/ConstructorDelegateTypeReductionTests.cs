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
public class ConstructorDelegateTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D value) {} } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D Mapper(global::Example.D value); }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public delegate global::Example.D Mapper(global::Example.D value); } }", "global::Example.D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public C(global::System.Uri value) {} } }", "global::System.Uri", "Uri")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; } public delegate global::System.Uri Mapper(global::System.Uri value); }", "global::System.Uri", "Uri")]
    public void SupportedDeclarationTypesPreserveConstructorAndDelegateContracts(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [TestCase("namespace Example { public class D {} public class C { public C(ref global::Example.D first, out global::Example.D second, in global::Example.D third) { second = first; } } }")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D Mapper(ref global::Example.D first, out global::Example.D second); }")]
    public void RefOutAndInContractsArePreserved(string source)
    {
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void ConstructorChainingTargetAndArgumentsArePreserved()
    {
        const string source = "namespace Example { public class D {} public class C { public C(global::Example.D value) : this(value, true) {} private C(D value, bool marker) {} } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void ConstructorCallerArgumentExpressionKeepsExecutableText()
    {
        const string source = "namespace Example { public class D {} public class C { public C(global::Example.D value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string expression = null) {} public static C Create() => new C(new global::Example.D()); } }";
        AssertRewrite(source, source.Replace("C(global::Example.D value", "C(D value"));
    }

    [Test]
    public void DelegateInvocationKeepsItsTargetAndArguments()
    {
        const string source = "namespace Example { public class D {} public delegate global::Example.D Mapper(global::Example.D value); public class C { public static D Identity(D value) => value; public static D Call() { Mapper map = Identity; return map(null); } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesDeclarationImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class D {} public delegate global::Example.D Mapper(global::Example.D value); }"
            : "using System; namespace Example { public class C { public Uri Witness; public C(global::System.Uri value) {} } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, DocumentationMode.None);
    }

    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D value) {} } }")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D Mapper(); }")]
    public void AnnotatedDeclarationTypeIsRetained(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var prefix = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-constructor-delegate-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void MissingConstructorParameterTypeRetainsErrorAndSource()
    {
        const string source = "namespace Example { public class C { public C(global::Missing.D value) {} } }";
        AssertRewrite(source, source, expectedMissingType: true);
    }

    [Test]
    public void ConstructorOverloadSelectionIsPreserved()
    {
        const string source = "namespace Example { public class D {} public class C { public C(global::Example.D value) {} public C(object value) {} public static C Create() => new C(null); } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase("namespace Example { public class D {} public class C<D> { public C(global::Example.D value) {} } }")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D Mapper<D>(global::Example.D value); }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public delegate global::Example.D Mapper(global::Example.D value); }")]
    [TestCase("using System; namespace Example { public delegate global::System.Uri Mapper(global::System.Uri value); }")]
    [TestCase("namespace Example { public class D<T> {} public delegate global::Example.D<int> Mapper(global::Example.D<int> value); }")]
    [TestCase("namespace Example { public class D {} public class C(global::Example.D value) {} }")]
    [TestCase("namespace Example { public class D {} public delegate global::Example./*keep*/D Mapper(); }")]
    [TestCase("#define X\nnamespace Example { public class D {} public delegate global::Example.D Mapper(); }")]
    public void UnsupportedOrCollidingFormsRetainOriginalSource(string source)
    {
        AssertRewrite(source, source);
    }

    private static CSharpCompilation Compile(SyntaxTree tree)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("ConstructorDelegateFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertRewrite(string source, string expected,
        DocumentationMode documentationMode = DocumentationMode.Parse, bool expectedMissingType = false)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree);
        if (expectedMissingType)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
            var parameter = tree.GetRoot().DescendantNodes().OfType<ParameterSyntax>().Single();
            Assert.That(before.GetSemanticModel(tree).GetDeclaredSymbol(parameter)!.Type.TypeKind, Is.EqualTo(TypeKind.Error));
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string Method(IMethodSymbol m)
        {
            string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}@{t.ContainingAssembly?.Identity}:{t.TypeKind}:{t.NullableAnnotation}";
            return $"{m.MethodKind}:{m.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{Type(m.ReturnType)}|" +
                string.Join(";", m.Parameters.Select(p => $"{p.Ordinal}:{p.RefKind}:{p.ScopedKind}:{p.HasExplicitDefaultValue}:{(p.HasExplicitDefaultValue ? p.ExplicitDefaultValue : null)}:{Type(p.Type)}"));
        }
        static string[] Contracts(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<ConstructorDeclarationSyntax>().Select(x => Method(model.GetDeclaredSymbol(x)!))
                .Concat(tree.GetRoot().DescendantNodes().OfType<DelegateDeclarationSyntax>().Select(x => Method(model.GetDeclaredSymbol(x)!.DelegateInvokeMethod!))).ToArray();
        }
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        static string[] Creations(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Select(x =>
            {
                var operation = model.GetOperation(x) as IObjectCreationOperation;
                Assert.That(operation?.Constructor, Is.Not.Null);
                return Method(operation!.Constructor!) + "|" + string.Join(";", operation.Arguments.Select(a =>
                    $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.InConversion.MethodSymbol?.ToDisplayString()}:{a.Value.ConstantValue}"));
            }).ToArray();
        }
        Assert.That(Creations(after), Is.EqualTo(Creations(before)));
        static string[] Initializers(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<ConstructorInitializerSyntax>().Select(x =>
            {
                var target = model.GetSymbolInfo(x).Symbol as IMethodSymbol;
                Assert.That(target, Is.Not.Null);
                return Method(target!) + "|" + string.Join(";", x.ArgumentList.Arguments.Select(a =>
                {
                    var conversion = model.GetConversion(a.Expression);
                    return $"{a.NameColon?.Name.Identifier.ValueText}:{a.RefKindKeyword.ValueText}:{model.GetTypeInfo(a.Expression).ConvertedType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{conversion.Exists}:{conversion.IsIdentity}:{conversion.IsReference}";
                }));
            }).ToArray();
        }
        Assert.That(Initializers(after), Is.EqualTo(Initializers(before)));
        static string[] Invocations(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(x =>
            {
                var operation = model.GetOperation(x) as IInvocationOperation;
                Assert.That(operation, Is.Not.Null);
                return Method(operation!.TargetMethod) + "|" + string.Join(";", operation.Arguments.Select(a =>
                    $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.Value.ConstantValue}"));
            }).ToArray();
        }
        Assert.That(Invocations(after), Is.EqualTo(Invocations(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(!expectedMissingType), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
