// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class Task03SourceObservationAcceptanceTests
{
    private const string SafeHelpers = " private object Pass(object value) => value; private object Generic<T>() => typeof(T); private string CaptureOther(object first, object value, [CallerArgumentExpression(\"first\")] string text = \"\") => text; private string Capture(object value, [CallerArgumentExpression(\"value\")] string text = \"\") => text;";
    private const string ObservedHelper = " private static string Capture(object value, [CallerArgumentExpression(\"value\")] string text = \"\") => text;";
    private const string Header = "using System; using System.Runtime.CompilerServices; namespace Sample { public class Clock {";

    [TestCase(false)]
    [TestCase(true)]
    public void OriginalPrivateHelperOutcomesPreserveIndependentSeedAndObservedText(bool captured)
    {
        var source = Header + " public object M(object value) { global::System.Exception seed = default; return " +
            (captured ? "Capture" : "Pass") + "(typeof(global::System.Exception)); }" +
            (captured ? ObservedHelper : SafeHelpers) + " } }";
        var expected = source.Replace("global::System.Exception seed", "Exception seed");
        if (!captured)
        {
            expected = expected.Replace("typeof(global::System.Exception)", "typeof(Exception)");
        }
        AssertOutcomes(source, expected, captured ? new[] { true } : new[] { false }, captured);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EqualLookingOperandsHaveIndependentOutcomesWithinOneDocument(bool observedFirst)
    {
        const string safe = " public object Safe(object value) { global::System.Exception seed = default; return Pass(typeof(global::System.Exception)); }";
        const string captured = " public object Observed(object value) { global::System.Exception seed = default; return Capture(typeof(global::System.Exception)); }";
        var source = Header + (observedFirst ? captured + safe : safe + captured) + " private object Pass(object value) => value;" + ObservedHelper + " } }";
        var expected = source.Replace("global::System.Exception seed", "Exception seed")
            .Replace("Pass(typeof(global::System.Exception))", "Pass(typeof(Exception))");
        AssertOutcomes(source, expected, observedFirst ? new[] { true, false } : new[] { false, true }, capturedSupport: true);
    }

    private static string SupportSource(bool captured) => captured
        ? "using System; using System.Runtime.CompilerServices; namespace Sample { public class Consumer { public Consumer(object value, [CallerArgumentExpression(\"value\")] string text = \"\") {} } public static class Extensions { public static string CaptureExtension(this object value, [CallerArgumentExpression(\"value\")] string text = \"\") => text; } }"
        : "using System; using System.Runtime.CompilerServices; namespace Sample { public class Consumer { public Consumer(object value) {} } public class CapturedConsumer { public CapturedConsumer(object value, [CallerArgumentExpression(\"value\")] string text = \"\") {} } public static class Extensions { public static object IdentityExtension(this object value) => value; public static string CapturedExtension(this object value, [CallerArgumentExpression(\"value\")] string text = \"\") => text; } }";

    private static CSharpCompilation Compile(string source, bool capturedSupport)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("Task03Fixture_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source, path: "Clock.cs"), CSharpSyntaxTree.ParseText(SupportSource(capturedSupport), path: "Support.cs")],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void AssertOutcomes(string source, string expected, bool[] observed, bool capturedSupport)
    {
        var before = Compile(source, capturedSupport);
        var tree = before.SyntaxTrees.First();
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        var after = Compile(result.ToFullString(), capturedSupport);
        // Both actual compiler/operation/runtime oracles run before the desired spelling assertion.
        var original = Inspect(before, observed);
        var candidate = Inspect(after, observed);
        Assert.That(candidate.Seeds, Is.EqualTo(original.Seeds));
        Assert.That(candidate.Calls, Is.EqualTo(original.Calls));
        Assert.That(candidate.Runtime, Is.EqualTo(original.Runtime));
        Assert.That(candidate.EmitDiagnostics, Is.EqualTo(original.EmitDiagnostics));
        Assert.That(candidate.HiddenEmitCount, Is.LessThanOrEqualTo(original.HiddenEmitCount));
        static string[] Diagnostics(CSharpCompilation c) => c.GetDiagnostics()
            .Where(d => d.Id != "CS8019" || d.Severity != DiagnosticSeverity.Hidden || d.IsSuppressed)
            .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray();
        Assert.That(Diagnostics(after), Is.EqualTo(Diagnostics(before)));
        static int HiddenUnused(CSharpCompilation c) => c.GetDiagnostics().Count(d =>
            d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
        Assert.That(HiddenUnused(after), Is.LessThanOrEqualTo(HiddenUnused(before)));
        var callerBodies = result.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(SyntaxKind.PublicKeyword)).Select(m => m.Body!).ToArray();
        var shortenedSeeds = callerBodies.Count(b => ((LocalDeclarationStatementSyntax)b.Statements[0]).Declaration.Type.ToString() == "Exception");
        var retainedOperands = callerBodies.Count(b => b.DescendantNodes().OfType<TypeOfExpressionSyntax>().Single().Type.ToString() == "global::System.Exception");
        Assert.That(shortenedSeeds, Is.EqualTo(observed.Length));
        Assert.That(retainedOperands, Is.EqualTo(observed.Count(x => x)));
        // Bounded fixture-corpus counts before native Simplifier, not SDK/performance estimates.
        TestContext.WriteLine($"TASK03_COUNTS methods={observed.Length} candidateNames={2 * observed.Length} changedSeeds={shortenedSeeds} changedOperands={observed.Length - retainedOperands} retainedObserved={retainedOperands}");
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        Assert.That(result.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString()),
            Is.EqualTo(tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString())));
    }

    private static (string[] Seeds, string[] Calls, string[] Runtime, string[] EmitDiagnostics, int HiddenEmitCount) Inspect(CSharpCompilation compilation, bool[] observed)
    {
        Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        var tree = compilation.SyntaxTrees.First(); var model = compilation.GetSemanticModel(tree);
        var clock = compilation.GetTypeByMetadataName("Sample.Clock")!;
        Assert.That(clock.GetMembers().OfType<IFieldSymbol>(), Is.Empty, "Retain the original body-only, zero-field shape.");
        foreach (var name in new[] { "Sample.Consumer", "Sample.Extensions" })
        {
            Assert.That(compilation.GetTypeByMetadataName(name)!.DeclaringSyntaxReferences.Single().SyntaxTree, Is.SameAs(compilation.SyntaxTrees.Last()));
        }
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Modifiers.Any(SyntaxKind.PublicKeyword)).ToArray();
        Assert.That(methods.Length, Is.EqualTo(observed.Length));
        var seeds = new string[methods.Length]; var calls = new string[methods.Length];
        for (var i = 0; i < methods.Length; i++)
        {
            var method = methods[i];
            Assert.That(method.Body!.Statements.Count, Is.EqualTo(2));
            var variable = ((LocalDeclarationStatementSyntax)method.Body.Statements[0]).Declaration.Variables.Single();
            var local = (ILocalSymbol)model.GetDeclaredSymbol(variable)!;
            Assert.That(local.Name, Is.EqualTo("seed"));
            Assert.That(SymbolEqualityComparer.Default.Equals(local.Type, compilation.GetTypeByMetadataName("System.Exception")), Is.True);
            Assert.That(model.GetOperation(variable.Initializer!.Value), Is.InstanceOf<IDefaultValueOperation>());
            seeds[i] = local.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "|" + local.Type.ContainingAssembly!.Identity;
            var invocationSyntax = (InvocationExpressionSyntax)((ReturnStatementSyntax)method.Body.Statements[1]).Expression!;
            var invocation = (IInvocationOperation)model.GetOperation(invocationSyntax)!;
            var helper = invocation.TargetMethod;
            Assert.That(SymbolEqualityComparer.Default.Equals(helper, clock.GetMembers(observed[i] ? "Capture" : "Pass").Single()), Is.True);
            Assert.That(helper.DeclaredAccessibility, Is.EqualTo(Accessibility.Private));
            Assert.That(helper.IsStatic, Is.EqualTo(observed[i]));
            Assert.That(helper.MethodKind, Is.EqualTo(MethodKind.Ordinary));
            Assert.That(helper.Arity, Is.Zero);
            Assert.That(invocationSyntax.ArgumentList.Arguments.Count, Is.EqualTo(1));
            var argument = invocationSyntax.ArgumentList.Arguments.Single();
            var typeOf = (ITypeOfOperation)model.GetOperation(argument.Expression)!;
            Assert.That(SymbolEqualityComparer.Default.Equals(typeOf.TypeOperand, compilation.GetTypeByMetadataName("System.Exception")), Is.True);
            Assert.That(helper.Parameters[0].GetAttributes(), Is.Empty);
            if (observed[i])
            {
                var attribute = helper.Parameters[1].GetAttributes().Single();
                Assert.That(attribute.AttributeClass!.ToDisplayString(), Is.EqualTo("System.Runtime.CompilerServices.CallerArgumentExpressionAttribute"));
                Assert.That(attribute.ConstructorArguments.Single().Value, Is.EqualTo("value"));
                var captured = invocation.Arguments.Single(a => a.Parameter!.Ordinal == 1);
                Assert.That(captured.IsImplicit, Is.True);
                Assert.That(captured.ArgumentKind, Is.EqualTo(ArgumentKind.DefaultValue));
                Assert.That(captured.Value.ConstantValue.Value, Is.EqualTo("typeof(global::System.Exception)"));
                Assert.That(argument.ToString(), Is.EqualTo(captured.Value.ConstantValue.Value));
            }
            calls[i] = helper.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) + "|" +
                string.Join(";", invocation.Arguments.Select(a => $"{a.Parameter!.Ordinal}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.Value.ConstantValue}"));
        }
        using var stream = new MemoryStream(); var emitted = compilation.Emit(stream);
        Assert.That(emitted.Success, Is.True, string.Join(Environment.NewLine, emitted.Diagnostics));
        var runtimeClock = Assembly.Load(stream.ToArray()).GetType("Sample.Clock")!;
        var instance = Activator.CreateInstance(runtimeClock);
        var runtime = methods.Select((m, i) =>
        {
            var value = runtimeClock.GetMethod(m.Identifier.ValueText, BindingFlags.Public | BindingFlags.Instance)!.Invoke(instance, new object?[] { null });
            Assert.That(value, Is.EqualTo(observed[i] ? (object)"typeof(global::System.Exception)" : typeof(Exception)));
            return value!.ToString()!;
        }).ToArray();
        return (seeds, calls, runtime, emitted.Diagnostics
            .Where(d => d.Id != "CS8019" || d.Severity != DiagnosticSeverity.Hidden || d.IsSuppressed)
            .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray(),
            emitted.Diagnostics.Count(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed));
    }
}
