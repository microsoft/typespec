// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class EventTypeReductionTests
{
    [TestCase("namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }", "global::Example.Handler", "Handler")]
    [TestCase("namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed { add {} remove {} } } }", "global::Example.Handler", "Handler")]
    [TestCase("using System; namespace Example { public class C { public Action Witness; public event global::System.EventHandler Changed; } }", "global::System.EventHandler", "EventHandler")]
    [TestCase("namespace Example { public delegate void @class(); public class C { public event global::Example.@class Changed; } }", "global::Example.@class", "@class")]
    public void SupportedEventTypePreservesDelegateIdentity(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [TestCase("namespace Example { public delegate void Handler(); public interface I { event global::Example.Handler Changed; } }")]
    [TestCase("namespace Example { public delegate void Handler(); public abstract class C { public abstract event global::Example.Handler Changed; } }")]
    public void InterfaceAndAbstractEventContractsPreserveTheirIdentity(string source)
    {
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"));
    }

    [Test]
    public void EventSubscriptionTargetsAndHandlerConversionsArePreserved()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; public void OnChanged() {} public void Connect() { Changed += OnChanged; Changed -= OnChanged; } } }";
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"), eventAssignments: 2);
    }

    [Test]
    public void EventInitializerIsUntouched()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed = delegate {}; } }";
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"));
    }

    [Test]
    public void NullableCompilationDiagnosticsAndEventTypeArePreserved()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }";
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"), nullableContext: NullableContextOptions.Enable);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesEventImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }"
            : "using System; namespace Example { public class C { public Action Witness; public event global::System.EventHandler Changed; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.Handler", "Handler") : source,
            documentationMode: DocumentationMode.None);
    }

    [Test]
    public void AnnotatedEventTypeIsRetained()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var prefix = tree.GetRoot().DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-event-type");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        var compilation = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void MultipleEventDeclaratorsAndOtherDeclarationRulesCompose()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public global::Example.Handler Field; public global::Example.Handler Property { get; set; } public global::Example.Handler M(global::Example.Handler value) => value; public event global::Example.Handler First, Second; } }";
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"));
    }

    [TestCase("namespace Example { public delegate void Handler(); public class C<Handler> { public event global::Example.Handler Changed; } }")]
    [TestCase("using Handler = Example.Handler; namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }")]
    [TestCase("using System; namespace Example { public class C { public event global::System.EventHandler Changed; } }")]
    [TestCase("using System; namespace Example { public class C { public Action Witness; public event global::System.EventHandler<EventArgs> Changed; } }")]
    [TestCase("namespace Example { public delegate void Handler(); public class C { public event global::Example./*keep*/Handler Changed; } }")]
    [TestCase("#define X\nnamespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }")]
    [TestCase("namespace Example { public delegate void Handler(); public interface I { event Handler Changed; } public class C : I { event global::Example.Handler I.Changed { add {} remove {} } } }")]
    public void UnsupportedEventFormsRetainOriginalSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void InvalidNonDelegateEventTypeRetainsItsErrorAndSource()
    {
        const string source = "namespace Example { public class D {} public class C { public event global::Example.D Changed; } }";
        AssertRewrite(source, source, expectedError: "CS0066");
    }

    private static CSharpCompilation Compile(SyntaxTree tree, NullableContextOptions nullableContext = NullableContextOptions.Disable)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("EventFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: nullableContext));
    }

    private static void AssertRewrite(string source, string expected, string? expectedError = null,
        DocumentationMode documentationMode = DocumentationMode.Parse,
        NullableContextOptions nullableContext = NullableContextOptions.Disable, int? eventAssignments = null)
    {
        var options = new CSharpParseOptions(documentationMode: documentationMode);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var before = Compile(tree, nullableContext);
        if (expectedError != null)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == expectedError && d.Severity == DiagnosticSeverity.Error), Is.True);
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), options), nullableContext);
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        static string[] Events(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single();
            var model = c.GetSemanticModel(tree);
            var symbols = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(v => model.GetDeclaredSymbol(v)).OfType<IEventSymbol>()
                .Concat(tree.GetRoot().DescendantNodes().OfType<EventDeclarationSyntax>().Select(e => model.GetDeclaredSymbol(e)!));
            return symbols.Select(e => $"{e.Name}|{e.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{e.Type.ContainingAssembly?.Identity}|{e.Type.TypeKind}|{e.Type.NullableAnnotation}|{e.IsStatic}:{e.IsAbstract}:{e.IsVirtual}:{e.IsOverride}|{e.AddMethod?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{e.RemoveMethod?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}").ToArray();
        }
        Assert.That(Events(before).Length, Is.GreaterThan(0));
        Assert.That(Events(after), Is.EqualTo(Events(before)));
        static string[] Subscriptions(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single();
            var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.IsKind(SyntaxKind.AddAssignmentExpression) || a.IsKind(SyntaxKind.SubtractAssignmentExpression))
                .Select(a =>
                {
                    var target = model.GetSymbolInfo(a.Left).Symbol as IEventSymbol;
                    Assert.That(target, Is.Not.Null);
                    var conversion = model.GetConversion(a.Right);
                    return $"{a.Kind()}|{target!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{target.ContainingAssembly.Identity}|{conversion.Exists}:{conversion.IsImplicit}:{conversion.IsMethodGroup}:{conversion.IsUserDefined}|{conversion.MethodSymbol?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}";
                }).ToArray();
        }
        if (eventAssignments.HasValue)
        {
            Assert.That(Subscriptions(before).Length, Is.EqualTo(eventAssignments.Value));
        }
        Assert.That(Subscriptions(after), Is.EqualTo(Subscriptions(before)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(expectedError == null), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }
}
