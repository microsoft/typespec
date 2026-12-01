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
public class Task03SourceObservationSafetyTests
{
    private const string Qualified = "global::System.Exception";
    private const string SafeHelper = "private object Pass(object value) => value;";
    private static string Source(string helper = SafeHelper, string argument = "typeof(global::System.Exception)", string extra = "") =>
        "using System; namespace Sample { public class Clock { public object M(object value) { global::System.Exception seed = default; return Pass(" + argument + "); } " + helper + " " + extra + " } }";

    [TestCase("private object Pass(object value = null) => value;")]
    [TestCase("private object Pass(object value, string extra = null) => value;")]
    [TestCase("private object Pass([global::System.Diagnostics.CodeAnalysis.MaybeNull] object value) => value;")]
    [TestCase("[global::System.Obsolete] private object Pass(object value) => value;")]
    [TestCase("[return: global::System.Diagnostics.CodeAnalysis.MaybeNull] private object Pass(object value) => value;")]
    public void UnknownHelperContractRetainsOperandButNotIndependentSeed(string helper)
    {
        var source = Source(helper);
        AssertRewrite(source, source.Replace(Qualified + " seed", "Exception seed"));
    }

    [Test]
    public void ActualMoreSpecificCaeOverloadIsNotMistakenForSafeObjectHelper()
    {
        const string helper = SafeHelper + " private object Pass(Type value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string text = \"\") => text;";
        var source = Source(helper);
        // The actual Type parameter already uses System, so the existing local rule
        // can shorten the independent seed; the selected CAE overload must retain typeof.
        AssertRewrite(source, source.Replace(Qualified + " seed", "Exception seed"), requireCapture: true, requiredParameterType: "System.Type");
    }

    [Test]
    public void UnselectedObservingOverloadDoesNotVetoActualSafeHelper()
    {
        const string helper = SafeHelper + " private object Pass(int value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string text = \"\") => text;";
        var source = Source(helper);
        AssertRewrite(source, source.Replace(Qualified, "Exception"), requiredParameterType: "object");
    }

    [Test]
    public void UsedImportLocalEditDoesNotDuplicateSeedEdit()
    {
        var source = Source(extra: "private Exception Witness() => null;");
        AssertRewrite(source, source.Replace(Qualified, "Exception"));
    }

    [Test]
    public void DifferentSeedAndOperandTypesDoNotAcquireProfilePermission()
    {
        var source = Source(argument: "typeof(global::System.Uri)");
        AssertRewrite(source, source);
    }

    [Test]
    public void NonDefaultInitializerIsOutsideAdoptedProfile()
    {
        var source = Source().Replace("seed = default", "seed = new global::System.Exception()");
        AssertRewrite(source, source);
    }

    [Test]
    public void GenericHelperInvocationIsOutsideAdoptedProfile()
    {
        var source = Source("private object Pass<T>(object value) => value;").Replace("return Pass(", "return Pass<int>(");
        AssertRewrite(source, source);
    }

    [Test]
    public void GenericCallerIsOutsideAdoptedProfile()
    {
        var source = Source().Replace("object M(object", "object M<T>(object");
        AssertRewrite(source, source);
    }

    [Test]
    public void CapturedLambdaRetainsItsEntireArgumentText()
    {
        const string source = "using System; namespace Sample { public class Clock { public object M(object value) { return Capture(() => { global::System.Exception seed = default; return Pass(typeof(global::System.Exception)); }); } private object Pass(object value) => value; private string Capture(Func<object> factory, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"factory\")] string text = \"\") => text; } }";
        AssertRewrite(source, source, requireCapture: true);
    }

    [Test]
    public void LocalFunctionDoesNotAcquireMemberMethodProfile()
    {
        const string source = "using System; namespace Sample { public class Clock { public object M(object value) { object Local(object input) { global::System.Exception seed = default; return Pass(typeof(global::System.Exception)); } return Local(value); } private object Pass(object value) => value; } }";
        AssertRewrite(source, source);
    }

    [TestCase(ReportDiagnostic.Warn)]
    [TestCase(ReportDiagnostic.Error)]
    [TestCase(ReportDiagnostic.Suppress)]
    public void OriginalUnusedImportPolicyIsNotBypassed(ReportDiagnostic reporting)
    {
        var source = Source();
        AssertRewrite(source, source, reporting: reporting);
    }

    [Test]
    public void AliasEnvironmentDoesNotGrantProfileImportPermission()
    {
        var source = Source().Replace("using System;", "using System; using Alias = System.Exception;");
        AssertRewrite(source, source);
    }

    [Test]
    public void DirectiveExcludesTheWholeOriginalDocument()
    {
        var source = "#define X\n" + Source();
        AssertRewrite(source, source);
    }

    [Test]
    public void OperandInteriorTriviaDoesNotBlockIndependentSeed()
    {
        var source = Source(argument: "typeof(global::System./* keep */Exception)");
        AssertRewrite(source, source.Replace(Qualified + " seed", "Exception seed"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OpaqueTypeAnnotationsDoNotAuthorizeOrEraseTheirOccurrence(bool seedAnnotation)
    {
        var source = Source(); var compilation = Compile(source, ReportDiagnostic.Default);
        var tree = compilation.SyntaxTrees.Single(); var root = tree.GetRoot();
        TypeSyntax target = seedAnnotation
            ? root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Single().Declaration.Type
            : root.DescendantNodes().OfType<TypeOfExpressionSyntax>().Single().Type;
        var annotation = new SyntaxAnnotation("opaque-body-type");
        tree = tree.WithRootAndOptions(root.ReplaceNode(target, target.WithAdditionalAnnotations(annotation)), tree.Options);
        compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        var expected = seedAnnotation ? source.Replace("typeof(" + Qualified + ")", "typeof(Exception)")
            : source.Replace(Qualified + " seed", "Exception seed");
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    private static CSharpCompilation Compile(string source, ReportDiagnostic reporting)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("Task03Safety", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithSpecificDiagnosticOptions(
                new[] { new KeyValuePair<string, ReportDiagnostic>("CS8019", reporting) }));
    }

    private static void AssertRewrite(string source, string expected, bool requireCapture = false,
        string? requiredParameterType = null, ReportDiagnostic reporting = ReportDiagnostic.Default)
    {
        var before = Compile(source, reporting); var tree = before.SyntaxTrees.Single();
        var model = before.GetSemanticModel(tree);
        var calls = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(n => model.GetOperation(n)).OfType<IInvocationOperation>().ToArray();
        if (requireCapture)
        {
            Assert.That(calls.SelectMany(c => c.Arguments).Any(a => a.IsImplicit && a.Value.ConstantValue.HasValue &&
            a.Value.ConstantValue.Value is string text && text.Contains(Qualified, StringComparison.Ordinal)), Is.True);
        }
        if (requiredParameterType != null)
        {
            Assert.That(calls.Single().TargetMethod.Parameters[0].Type.ToDisplayString(), Is.EqualTo(requiredParameterType));
        }
        if (reporting is ReportDiagnostic.Warn or ReportDiagnostic.Error)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity ==
            (reporting == ReportDiagnostic.Warn ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error)), Is.True);
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model);
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(result.ToFullString(), reporting);
        static string[] Diagnostics(IEnumerable<Diagnostic> ds) => ds
            .Where(d => d.Id != "CS8019" || d.Severity != DiagnosticSeverity.Hidden || d.IsSuppressed)
            .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray();
        static int HiddenUnused(IEnumerable<Diagnostic> ds) => ds.Count(d =>
            d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
        Assert.That(HiddenUnused(after.GetDiagnostics()), Is.LessThanOrEqualTo(HiddenUnused(before.GetDiagnostics())));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        Assert.That(result.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString()),
            Is.EqualTo(tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString())));
        static string[] Facts(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            var locals = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(n => model.GetDeclaredSymbol(n)).OfType<ILocalSymbol>()
                .Select(s => $"local:{s.Name}|{s.Type.ToDisplayString()}|{s.Type.ContainingAssembly?.Identity}|{s.Type.NullableAnnotation}");
            var types = tree.GetRoot().DescendantNodes().OfType<TypeOfExpressionSyntax>().Select(n => (ITypeOfOperation)model.GetOperation(n)!)
                .Select(t => $"typeof:{t.TypeOperand.ToDisplayString()}|{t.TypeOperand.ContainingAssembly?.Identity}");
            var calls = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(n => model.GetOperation(n)).OfType<IInvocationOperation>()
                .Select(c => $"call:{c.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|" +
                    string.Join(";", c.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.Value.ConstantValue}")));
            return locals.Concat(types).Concat(calls).ToArray();
        }
        Assert.That(Facts(before).Length, Is.GreaterThan(0));
        Assert.That(Facts(after), Is.EqualTo(Facts(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.True, string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(HiddenUnused(bEmit.Diagnostics), Is.LessThanOrEqualTo(HiddenUnused(aEmit.Diagnostics)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
    }
}
