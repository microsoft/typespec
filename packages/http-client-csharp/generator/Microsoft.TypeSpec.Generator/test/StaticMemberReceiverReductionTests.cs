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
public class StaticMemberReceiverReductionTests
{
    [Test]
    public void OriginalUnobservedStaticReceiverStillReduces()
    {
        // Exact historical nonconditional C5 positive; receiver elimination is a separate rule.
        const string source = "namespace Sample{public class Clock{public static int Number()=>1;public static int Entry()=>global::Sample.Clock.Number();}}";
        AssertRewrite(source, source.Replace("global::Sample.Clock.Number", "Clock.Number"), runtimeType: "Sample.Clock", expectedRuntime: 1);
    }

    [TestCase("using System.Text.Json; namespace Example { public class C { public JsonDocument M(string value) => global::System.Text.Json.JsonDocument.Parse(value); } }", "global::System.Text.Json.JsonDocument", "JsonDocument")]
    [TestCase("using System.Globalization; namespace Example { public class C { public CultureInfo M() => global::System.Globalization.CultureInfo.InvariantCulture; } }", "global::System.Globalization.CultureInfo", "CultureInfo")]
    [TestCase("using System.Text.Json; namespace Example { public class C { public JsonValueKind M() => global::System.Text.Json.JsonValueKind.String; } }", "global::System.Text.Json.JsonValueKind", "JsonValueKind")]
    [TestCase("namespace Example { public static class Options { public static readonly object Wire = new object(); } public class C { public object M() => global::Example.Options.Wire; } }", "global::Example.Options", "Options")]
    [TestCase("using System; namespace Example { public class C { public Array Witness; public T[] M<T>() => global::System.Array.Empty<T>(); } }", "global::System.Array", "Array")]
    public void StaticReceiverShorteningPreservesSelectedMethodFieldPropertyAndEnum(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [Test]
    public void SameTypeReceiverMayShortenWithoutEliminatingTheType()
    {
        const string source = "namespace Example { public static class Options { public static readonly object Wire = new object(); public static object M() => global::Example.Options.Wire; } }";
        AssertRewrite(source, source.Replace("global::Example.Options.Wire", "Options.Wire"));
    }

    [TestCase("namespace Example { public class Clock { public static int Number() => 1; } public class Value { public int Number() => 2; } public class C { public int M() { var Clock = new Value(); return global::Example.Clock.Number(); } } }")]
    [TestCase("using System; namespace Example { public class C { public DateTimeOffset M(DateTimeOffset DateTimeOffset, object System) => global::System.DateTimeOffset.Now; } }")]
    [TestCase("using Clock = Other.Clock; namespace Other { public class Clock { public static int Number() => 2; } } namespace Example { public class Clock { public static int Number() => 1; } public class C { public int M() => global::Example.Clock.Number(); } }")]
    [TestCase("namespace Example { public class Clock { public static int Number() => 1; } public class C<Clock> { public int M() => global::Example.Clock.Number(); } }")]
    [TestCase("namespace Example { public class Clock { public static int Number() => 1; } public class C { public int M() => global::Example./* keep */Clock.Number(); } }")]
    [TestCase("namespace Example { public class Clock { public static int Value; } public class C { public string M() => nameof(global::Example.Clock.Value); } }")]
    [TestCase("using System; namespace Example { public class C { public Func<int, string> M() => global::System.Convert.ToString; } }")]
    [TestCase("#define X\nnamespace Example { public class Clock { public static int Number() => 1; } public class C { public int M() => global::Example.Clock.Number(); } }")]
    public void ValueShadowAliasTypeParameterAndReceiverTriviaRetainSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void NullableDisableHeaderAllowsStaticReceiverShortening()
    {
        const string source = "#nullable disable\nnamespace Example { public class Clock { public static int Number() => 1; } public class C { public int M() => global::Example.Clock.Number(); } }";
        AssertRewrite(source, source.Replace("global::Example.Clock.Number", "Clock.Number"));
    }

    [Test]
    public void UnusedNormalImportActivatesForStaticReceiverUnderHiddenDiagnostic()
    {
        const string source = "using System.Text.Json; namespace Example { public class C { public object M(string value) => global::System.Text.Json.JsonDocument.Parse(value); } }";
        AssertRewrite(source, source.Replace("global::System.Text.Json.JsonDocument", "JsonDocument"), allowHiddenUnusedRemoval: true);
    }

    [TestCase(ReportDiagnostic.Warn)]
    [TestCase(ReportDiagnostic.Error)]
    public void UnusedImportWarningOrErrorRetainsStaticReceiver(ReportDiagnostic reporting)
    {
        const string source = "using System.Text.Json; namespace Example { public class C { public object M(string value) => global::System.Text.Json.JsonDocument.Parse(value); } }";
        AssertRewrite(source, source, reporting: reporting);
    }

    [Test]
    public void OpaqueReceiverAnnotationIsRetained()
    {
        const string source = "namespace Example { public class Clock { public static int Number() => 1; } public class C { public int M() => global::Example.Clock.Number(); } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var receiver = tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>().First(m => m.Name.Identifier.ValueText == "Number").Expression;
        var annotation = new SyntaxAnnotation("opaque-static-receiver");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(receiver, receiver.WithAdditionalAnnotations(annotation)), tree.Options);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("AnnotatedStaticReceiver", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HistoricalHandlerConstructorCaptureRetainsOriginalReceiverText(bool nested)
    {
        const string types = "using System.Runtime.CompilerServices;[InterpolatedStringHandler]public ref struct H{public readonly string Text;public H(int literalLength,int formattedCount,Sample.Clock receiver,[CallerArgumentExpression(\"receiver\")]string text=\"\"){Text=text;}public void AppendLiteral(string text){}public void AppendFormatted(int value){}}";
        const string receiver = "global::Sample.Clock";
        var value = nested ? "Wrap(" + receiver + ".Make())" : receiver + ".Make()";
        var source = types + "namespace Sample{public class Clock{public static Clock Make()=>new Clock();private static Clock Wrap(Clock value)=>value;private static string Capture(Clock value,[InterpolatedStringHandlerArgument(\"value\")]H handler)=>handler.Text;public static string Entry()=>Capture(" + value + ",$\"{1}\");}}";
        AssertRewrite(source, source, runtimeType: "Sample.Clock", expectedRuntime: value);
    }

    [Test]
    public void TargetTypedInterpolatedStringHandlerCaptureRetainsReceiver()
    {
        const string source = "using System.Runtime.CompilerServices; [InterpolatedStringHandler] public ref struct H { public string Text { get; private set; } public H(int literalLength, int formattedCount) => Text = \"\"; public void AppendFormatted<T>(T value, [CallerArgumentExpression(\"value\")] string expr = \"\") => Text = expr; } namespace Example { public class Clock { public static int Number() => 1; public static string Entry() { H h = $\"{(global::Example.Clock.Number())}\"; return h.Text; } } }";
        AssertRewrite(source, source, runtimeType: "Example.Clock", expectedRuntime: "global::Example.Clock.Number()");
    }

    [Test]
    public void ExtensionMethodCallerArgumentExpressionRetainsObservedReceiver()
    {
        const string source = "using System.Runtime.CompilerServices; namespace Example { public static class CaptureExtensions { public static string Capture<T>(this T value, [CallerArgumentExpression(\"value\")] string expr = \"\") => expr; } public class Clock { public static int Number() => 1; public static string Entry() => global::Example.Clock.Number().Capture(); } }";
        AssertRewrite(source, source, runtimeType: "Example.Clock", expectedRuntime: "global::Example.Clock.Number()");
    }

    [Test]
    public void ActualCallerArgumentExpressionConstantRetainsObservedReceiver()
    {
        const string source = "using System.Runtime.CompilerServices; namespace Example { public class Clock { public static int Number() => 1; private static string Capture(int value, [CallerArgumentExpression(\"value\")] string text = null) => text; public static string Entry() => Capture(global::Example.Clock.Number()); } }";
        AssertRewrite(source, source, runtimeType: "Example.Clock", expectedRuntime: "global::Example.Clock.Number()", requiredCapture: "global::Example.Clock.Number()");
    }

    private static void AssertRewrite(string source, string expected, string? runtimeType = null, object? expectedRuntime = null,
        string? requiredCapture = null, bool allowHiddenUnusedRemoval = false, ReportDiagnostic reporting = ReportDiagnostic.Default)
    {
        CSharpCompilation Compile(SyntaxTree tree)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithSpecificDiagnosticOptions(new[] { new System.Collections.Generic.KeyValuePair<string, ReportDiagnostic>("CS8019", reporting) });
            return CSharpCompilation.Create("StaticReceiverFixture", [tree], references, options);
        }
        var tree = CSharpSyntaxTree.ParseText(source); var before = Compile(tree); var model = before.GetSemanticModel(tree);
        var targets = tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(m => m.Expression.ToString().StartsWith("global::") &&
            model.GetSymbolInfo(m.Expression).Symbol is INamedTypeSymbol && model.GetSymbolInfo(m).Symbol is { IsStatic: true }).ToArray();
        Assert.That(targets, Is.Not.Empty, "Require an actual type receiver and selected static member before spelling checks.");
        if (requiredCapture is not null)
        {
            var call = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single(c => c.Expression.ToString() == "Capture");
            Assert.That(model.GetOperation(call), Is.InstanceOf<IInvocationOperation>());
            var operation = (IInvocationOperation)model.GetOperation(call)!;
            Assert.That(operation.Arguments.Single(a => a.IsImplicit).Value.ConstantValue.Value, Is.EqualTo(requiredCapture));
        }
        static string Type(ITypeSymbol? type) => type switch
        {
            INamedTypeSymbol named => $"{named.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{named.ContainingAssembly?.Identity}:{named.NullableAnnotation}<{string.Join(",", named.TypeArguments.Select(Type))}>",
            IArrayTypeSymbol array => $"array:{array.Rank}:{array.IsSZArray}:{array.NullableAnnotation}:{Type(array.ElementType)}",
            _ => $"{type?.TypeKind}:{type?.ToDisplayString()}:{type?.NullableAnnotation}"
        };
        static string Method(IMethodSymbol method) => $"{method.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{Type(method.ContainingType)}:{method.IsStatic}:{method.MethodKind}:{Type(method.ReturnType)}<{string.Join(",", method.TypeArguments.Select(Type))}>|{string.Join(",", method.Parameters.Select(p => $"{p.RefKind}:{Type(p.Type)}"))}";
        static string[] Operations(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree); var records = new System.Collections.Generic.List<string>();
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var operation = model.GetOperation(syntax);
                if (operation is INameOfOperation nameOf)
                {
                    records.Add($"nameof:{nameOf.ConstantValue.Value}");
                    continue;
                }
                Assert.That(operation, Is.InstanceOf<IInvocationOperation>());
                var call = (IInvocationOperation)operation!;
                records.Add($"call:{Method(call.TargetMethod)}|{string.Join(",", call.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.IsImplicit}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.OutConversion.IsIdentity}:{Type(a.Value.Type)}:{a.Value.ConstantValue.HasValue}:{a.Value.ConstantValue.Value}"))}");
            }
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                var symbol = model.GetSymbolInfo(syntax).Symbol;
                if (symbol is IFieldSymbol field)
                {
                    records.Add($"field:{field.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{Type(field.ContainingType)}:{field.IsStatic}:{field.IsConst}:{field.ConstantValue}:{Type(field.Type)}");
                }
                if (symbol is IPropertySymbol property)
                {
                    records.Add($"property:{property.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{Type(property.ContainingType)}:{property.IsStatic}:{property.IsIndexer}:{Type(property.Type)}");
                }
            }
            return records.ToArray();
        }
        using var a = new MemoryStream(); var aEmit = before.Emit(a);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model); var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString()));
        Assert.That(Operations(after), Is.EqualTo(Operations(before)));
        static bool HiddenUnused(Diagnostic d) => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed;
        if (allowHiddenUnusedRemoval)
        {
            Assert.That(before.GetDiagnostics().Any(HiddenUnused), Is.True);
        }
        if (reporting != ReportDiagnostic.Default)
        {
            var requiredSeverity = reporting == ReportDiagnostic.Warn ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error;
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == requiredSeverity && !d.IsSuppressed), Is.True);
        }
        string[] Diagnostics(System.Collections.Generic.IEnumerable<Diagnostic> diagnostics) => diagnostics
            .Where(d => !allowHiddenUnusedRemoval || !HiddenUnused(d))
            .Select(d => $"{d.Id}:{d.Severity}:{d.IsSuppressed}:{d.GetMessage()}").OrderBy(x => x).ToArray();
        Assert.That(after.GetDiagnostics().Count(HiddenUnused), Is.LessThanOrEqualTo(before.GetDiagnostics().Count(HiddenUnused)));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var b = new MemoryStream(); var bEmit = after.Emit(b);
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Count(HiddenUnused), Is.LessThanOrEqualTo(aEmit.Diagnostics.Count(HiddenUnused)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
        if (runtimeType is not null)
        {
            object? Execute(byte[] bytes) => Assembly.Load(bytes).GetType(runtimeType)!.GetMethod("Entry")!.Invoke(null, null);
            Assert.That(Execute(a.ToArray()), Is.EqualTo(expectedRuntime));
            Assert.That(Execute(b.ToArray()), Is.EqualTo(expectedRuntime));
        }
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
    }
}
