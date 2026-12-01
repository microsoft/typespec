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
public class ConstructorDelegateConstructedTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D[] value) {} public D Witness; public object Anchor() => null; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public D Witness; public C(global::Example.D? value) {} } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public D Witness; } public delegate global::Example.D? Factory(global::Example.D? value); }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D? Factory(global::Example.D? value); public class C { public D Witness; public object Anchor() => null; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D? value) {} } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D[] Factory(global::Example.D[] value); }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D[,] value) {} } }", "global::Example.D", "D")]
    [TestCase("public class D {} public delegate global::D[] Factory(global::D[] value);", "global::D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri Witness; public C(global::System.Uri[] value) {} } }", "global::System.Uri", "Uri")]
    [TestCase("using System; namespace Example { public class C { public DateTime Witness; } public delegate global::System.DateTime? Factory(global::System.DateTime? value); }", "global::System.DateTime", "DateTime")]
    public void SupportedConstructedCallableSlotsPreserveDeclaredContracts(string source, string qualified, string shortened) =>
        AssertRewrite(source, source.Replace(qualified, shortened));

    [TestCase(NullableContextOptions.Disable, false)]
    [TestCase(NullableContextOptions.Warnings, false)]
    [TestCase(NullableContextOptions.Annotations, false)]
    [TestCase(NullableContextOptions.Enable, false)]
    [TestCase(NullableContextOptions.Disable, true)]
    [TestCase(NullableContextOptions.Warnings, true)]
    [TestCase(NullableContextOptions.Annotations, true)]
    [TestCase(NullableContextOptions.Enable, true)]
    public void ReferenceAndValueCallableAnnotationsArePreserved(NullableContextOptions context, bool valueType)
    {
        var source = $"namespace Example {{ public {(valueType ? "struct" : "class")} D {{}} public class C {{ public C(global::Example.D? value) {{}} }} public delegate global::Example.D? Factory(global::Example.D? value); }}";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), context);
    }

    [Test]
    public void ConstructorChainingAndSelectedCreationRemainUnchanged()
    {
        const string source = "namespace Example { public class D {} public class C { public C(global::Example.D[] value) : this(value, 0) {} private C(D[] value, int marker) {} public static C Create() => new C(null); } }";
        AssertRewrite(source, source.Replace("global::Example.D[] value", "D[] value"));
    }

    [Test]
    public void ConstructorDeclarationDoesNotChangeCapturedCreationArgument()
    {
        const string source = "namespace Example { public class D {} public class C { public C(global::Example.D? value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string text = null) {} public static C Create() => new C(default(global::Example.D)); } }";
        AssertRewrite(source, source.Replace("global::Example.D? value", "D? value"), capturedText: "default(global::Example.D)");
    }

    [Test]
    public void DelegateInvokeContractPreservesImplicitCallerArgumentConstant()
    {
        const string source = "namespace Example { public class D {} public delegate global::Example.D? Factory(global::Example.D? value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string text = null); public class C { public static object Observe(Factory factory) => factory(default(global::Example.D)); } }";
        AssertRewrite(source, source.Replace("global::Example.D?", "D?"), capturedText: "default(global::Example.D)");
    }

    [TestCase("namespace Example { public class D<T> {} public class C { public C(global::Example.D<int>[] value) {} } }")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D[][] Factory(global::Example.D[][] value); }")]
    [TestCase("namespace Example { public class D<T> {} public delegate global::Example.D<int>? Factory(global::Example.D<int>? value); }")]
    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D?[] value) {} } }")]
    [TestCase("using System; namespace Example { public class C { public C(global::System.Uri[] value) {} } }")]
    [TestCase("using System; namespace Example { public delegate global::System.Uri? Factory(global::System.Uri? value); }")]
    [TestCase("namespace Example { public class D {} public class C<D> { public C(global::Example.D[] value) {} } }")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D? Factory<D>(global::Example.D? value); }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public C(global::Example.D? value) {} } }")]
    [TestCase("namespace Example { public class D {} public class C(global::Example.D[] value) { public C() : this(null) {} } }")]
    public void UnsupportedCallableConstructionsAndSourceEnvironmentsRetainSpelling(string source) => AssertRewrite(source, source);

    [TestCase(true)]
    [TestCase(false)]
    public void OpaqueConstructorOrDelegateWrapperIsRetained(bool constructor)
    {
        var source = constructor
            ? "namespace Example { public class D {} public class C { public C(global::Example.D[] value) {} } }"
            : "namespace Example { public class D {} public delegate global::Example.D? Factory(); }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        TypeSyntax type = constructor
            ? tree.GetRoot().DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single().ParameterList.Parameters.Single().Type!
            : tree.GetRoot().DescendantNodes().OfType<DelegateDeclarationSyntax>().Single().ReturnType;
        var annotation = new SyntaxAnnotation("opaque-callable-wrapper");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(type, type.WithAdditionalAnnotations(annotation)), tree.Options);
        compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [TestCase(true, "[]")]
    [TestCase(true, "?")]
    [TestCase(false, "[]")]
    [TestCase(false, "?")]
    public void MissingCallableWrapperLeavesRetainActualErrors(bool constructor, string wrapper)
    {
        var source = constructor
            ? $"namespace Example {{ public class C {{ public C(global::Missing.D{wrapper} value) {{}} }} }}"
            : $"namespace Example {{ public delegate global::Missing.D{wrapper} Factory(global::Missing.D{wrapper} value); }}";
        AssertRewrite(source, source, expectedError: "missing");
    }

    [TestCase("public class C { public C(global::Example.D[] value) {} }", "CS0611")]
    [TestCase("public delegate global::Example.D[] Factory();", "CS0611")]
    [TestCase("public delegate void Factory(global::Example.D[] value);", "CS0611")]
    [TestCase("public delegate global::Example.D[] Factory(global::Example.D[] value);", "CS0611")]
    [TestCase("public class C { public C(global::Example.D? value) {} }", "CS0306")]
    [TestCase("public delegate global::Example.D? Factory(global::Example.D? value);", "CS0306")]
    public void RefLikeCallableWrappersRetainSpecificErrors(string declaration, string error)
    {
        var source = "namespace Example { public ref struct D {} " + declaration + " }";
        AssertRewrite(source, source, expectedError: error);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RefOutInAndScopedCallableParametersPreserveContracts(bool constructor)
    {
        var source = constructor
            ? "namespace Example { public class D {} public class C { public C(scoped ref global::Example.D[] first, out global::Example.D? second, in global::Example.D? third) { second = third; } } }"
            : "namespace Example { public class D {} public delegate void Factory(scoped ref global::Example.D[] first, out global::Example.D? second, in global::Example.D? third); }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void DocumentationModeNonePreservesCallableImportBoundary(bool constructor, bool sameNamespace)
    {
        var source = sameNamespace
            ? constructor ? "namespace Example { public class D {} public class C { public C(global::Example.D[] value) {} } }"
                : "namespace Example { public class D {} public delegate global::Example.D? Factory(global::Example.D? value); }"
            : constructor ? "using System; namespace Example { public class C { public Uri Witness; public C(global::System.Uri[] value) {} } }"
                : "using System; namespace Example { public class C { public Uri Witness; } public delegate global::System.Uri? Factory(global::System.Uri? value); }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, documentationMode: DocumentationMode.None);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ActivatingScalarFieldDoesNotGrantCallableImportPermission(bool constructor)
    {
        var source = constructor
            ? "using System; namespace Example { public class C { public global::System.Uri Witness; public C(global::System.Uri[] value) {} } }"
            : "using System; namespace Example { public class C { public global::System.Uri Witness; } public delegate global::System.Uri? Factory(global::System.Uri? value); }";
        AssertRewrite(source, source.Replace("global::System.Uri Witness", "Uri Witness"), allowHiddenUnusedRemoval: true);
    }

    [Test]
    public void NestedNamedDelegateUsesItsActualInvokeContract()
    {
        const string source = "namespace Example { public class D {} public class C { public delegate global::Example.D[] Factory(global::Example.D? value); } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void ScalarAndWrapperCallableSlotsComposeAgainstOriginalSnapshot()
    {
        const string source = "namespace Example { public class D {} public class C { public C(global::Example.D plain, global::Example.D[] values, global::Example.D? optional = null) {} } public delegate global::Example.D[] Factory(global::Example.D plain, global::Example.D[] values, global::Example.D? optional = null); }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DescendantCallableArrayAnnotationsAreRetained(bool rank)
    {
        const string source = "namespace Example { public class D {} public delegate global::Example.D[,] Factory(); }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        var array = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().Single();
        SyntaxNode target = rank ? array.RankSpecifiers.Single() : array.ElementType;
        var annotation = new SyntaxAnnotation("opaque-callable-child");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(target, target.WithAdditionalAnnotations(annotation)), tree.Options);
        compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void ConstructorOmittedDefaultIsAnActualCreationArgument()
    {
        const string source = "namespace Example { public class D {} public class C { public C(global::Example.D[] value = null) {} public static C Create() => new C(); } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), requireDefault: true);
    }

    [Test]
    public void DelegateOmittedDefaultIsAnActualInvokeArgument()
    {
        const string source = "namespace Example { public class D {} public delegate global::Example.D? Factory(global::Example.D? value = null); public class C { public static D? Observe(Factory factory) => factory(); } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), requireDefault: true);
    }

    [Test]
    public void MethodGroupChoosesActualWrapperOverload()
    {
        const string source = "namespace Example { public class D {} public delegate global::Example.D[] Factory(global::Example.D[] value); public class C { private static D[] Choose(D[] value) => value; private static object Choose(object value) => value; public static D[] Observe(D[] value) { Factory factory = Choose; return factory(value); } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), requireMethodGroup: true);
    }

    [Test]
    public void DelegateRefReturnRetainsWrapperButReducesIndependentParameter()
    {
        const string source = "namespace Example { public class D {} public delegate ref global::Example.D[] Factory(ref global::Example.D[] value); }";
        AssertRewrite(source, source.Replace("ref global::Example.D[] value", "ref D[] value"));
    }

    [Test]
    public void BaseConstructorInitializerKeepsActualSelectedTarget()
    {
        const string source = "namespace Example { public class D {} public class B { protected B(D[] value) {} } public class C : B { public C(global::Example.D[] value) : base(value) {} } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void IllegalCallableSlotDoesNotVetoLegalIndependentParameter(bool constructor)
    {
        var source = constructor
            ? "namespace Example { public ref struct D {} public class S {} public class C { public C(global::Example.D[] bad, global::Example.S[] good) {} } }"
            : "namespace Example { public ref struct D {} public class S {} public delegate global::Example.D[] Factory(global::Example.S[] good); }";
        AssertRewrite(source, source.Replace("global::Example.S[] good", "S[] good"), expectedError: "CS0611");
    }

    private static CSharpCompilation Compile(string source, NullableContextOptions context, DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("ConstructorDelegateConstructedFixture", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: documentationMode))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context));
    }

    private static void AssertRewrite(string source, string expected, NullableContextOptions context = NullableContextOptions.Enable,
        string? capturedText = null, DocumentationMode documentationMode = DocumentationMode.Parse,
        string? expectedError = null, bool allowHiddenUnusedRemoval = false, bool requireDefault = false, bool requireMethodGroup = false)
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
        if (requireMethodGroup)
        {
            var group = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.ValueText == "factory").Initializer!.Value;
            Assert.That(model.GetConversion(group).IsMethodGroup, Is.True);
            Assert.That(((IMethodSymbol)model.GetSymbolInfo(group).Symbol!).Parameters[0].Type, Is.InstanceOf<IArrayTypeSymbol>());
        }
        if (requireDefault)
        {
            Assert.That(tree.GetRoot().DescendantNodes().Select(n => model.GetOperation(n)).Any(op => op switch
            {
                IObjectCreationOperation creation => creation.Arguments.Any(a => a.IsImplicit && a.ArgumentKind == ArgumentKind.DefaultValue),
                IInvocationOperation invocation => invocation.Arguments.Any(a => a.IsImplicit && a.ArgumentKind == ArgumentKind.DefaultValue),
                _ => false
            }), Is.True);
        }
        foreach (var initializer in tree.GetRoot().DescendantNodes().OfType<ConstructorInitializerSyntax>())
        {
            Assert.That(model.GetSymbolInfo(initializer).Symbol, Is.InstanceOf<IMethodSymbol>());
            Assert.That(model.GetOperation(initializer), Is.InstanceOf<IInvocationOperation>());
        }
        if (source != expected)
        {
            foreach (var parameter in tree.GetRoot().DescendantNodes().OfType<ParameterSyntax>().Where(p => p.Type is NullableTypeSyntax))
            {
                Assert.That(model.GetDeclaredSymbol(parameter)!.Type.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
            }
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<DelegateDeclarationSyntax>().Where(d => d.ReturnType is NullableTypeSyntax))
            {
                Assert.That(((INamedTypeSymbol)model.GetDeclaredSymbol(declaration)!).DelegateInvokeMethod!.ReturnType.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
            }
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model);
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(result.ToFullString(), context, documentationMode);
        static string Type(ITypeSymbol t) => $"{t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{t.ContainingAssembly?.Identity}|{t.NullableAnnotation}" +
            (t is IArrayTypeSymbol a ? $"[rank:{a.Rank};sz:{a.IsSZArray};{Type(a.ElementType)}]" : "") +
            (t is INamedTypeSymbol n && n.TypeArguments.Length > 0 ? $"<{string.Join(",", n.TypeArguments.Select(Type))}>" : "");
        static string Signature(IMethodSymbol m) => $"{m.MethodKind}:{m.Name}|{Type(m.ReturnType)}|{m.RefKind}|" +
            string.Join(";", m.Parameters.Select(p => $"{p.Name}:{Type(p.Type)}:{p.RefKind}:{p.ScopedKind}:{p.HasExplicitDefaultValue}:{(p.HasExplicitDefaultValue ? p.ExplicitDefaultValue : null)}"));
        static string[] Contracts(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            var constructors = tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Select(n => model.GetDeclaredSymbol(n)!)
                .SelectMany(t => t.InstanceConstructors.Where(m => !m.IsImplicitlyDeclared)).Select(Signature);
            var delegates = tree.GetRoot().DescendantNodes().OfType<DelegateDeclarationSyntax>().Select(n => (INamedTypeSymbol)model.GetDeclaredSymbol(n)!)
                .Select(d => $"delegate:{d.Name}|{Signature(d.DelegateInvokeMethod!)}");
            return constructors.Concat(delegates).ToArray();
        }
        Assert.That(Contracts(before).Length, Is.GreaterThan(0));
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        static string[] Calls(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            string Arguments(IEnumerable<IArgumentOperation> args) => string.Join(";", args.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.Value.ConstantValue}"));
            return tree.GetRoot().DescendantNodes().Select(n => n switch
            {
                ObjectCreationExpressionSyntax creation when model.GetOperation(creation) is IObjectCreationOperation op =>
                    $"new:{op.Constructor!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{op.Constructor.ContainingAssembly.Identity}|{Arguments(op.Arguments)}",
                InvocationExpressionSyntax invocation when model.GetOperation(invocation) is IInvocationOperation op =>
                    $"call:{op.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{op.TargetMethod.ContainingAssembly.Identity}|{Arguments(op.Arguments)}",
                ConstructorInitializerSyntax initializer when model.GetOperation(initializer) is IInvocationOperation op =>
                    $"initializer:{op.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{Arguments(op.Arguments)}",
                _ => null
            }).Where(x => x != null).Select(x => x!).ToArray();
        }
        if (capturedText != null)
        {
            Assert.That(Calls(before).Any(c => c.Contains(capturedText, StringComparison.Ordinal)), Is.True);
        }
        Assert.That(Calls(after), Is.EqualTo(Calls(before)));
        static string[] Groups(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Where(v => v.Initializer?.Value is IdentifierNameSyntax id && model.GetSymbolInfo(id).Symbol is IMethodSymbol)
                .Select(v => $"{model.GetSymbolInfo(v.Initializer!.Value).Symbol!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{model.GetConversion(v.Initializer.Value).IsMethodGroup}").ToArray();
        }
        Assert.That(Groups(after), Is.EqualTo(Groups(before)));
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
