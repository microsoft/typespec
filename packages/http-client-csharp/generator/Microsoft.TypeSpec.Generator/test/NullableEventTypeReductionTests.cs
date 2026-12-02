// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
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
public class NullableEventTypeReductionTests
{
    [TestCase("namespace Example { public delegate void Handler(); public class C { public Handler Witness; public event global::Example.Handler? Changed; } }", "global::Example.Handler", "Handler")]
    [TestCase("namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed; } }", "global::Example.Handler", "Handler")]
    [TestCase("namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed { add {} remove {} } } }", "global::Example.Handler", "Handler")]
    [TestCase("namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? First, Second; } }", "global::Example.Handler", "Handler")]
    [TestCase("public delegate void Handler(); public class C { public event global::Handler? Changed; }", "global::Handler", "Handler")]
    [TestCase("using System; namespace Example { public class C { public Action Witness; public event global::System.Action? Changed; } }", "global::System.Action", "Action")]
    public void NullableDelegateEventsPreserveActualContracts(string source, string qualified, string shortened) =>
        AssertRewrite(source, source.Replace(qualified, shortened));

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void NullableEventAnnotationsArePreservedInEveryContext(NullableContextOptions context)
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? First; public event global::Example.Handler? Second { add {} remove {} } } }";
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"), context, requireMetadata: true);
    }

    [Test]
    public void SubscriptionsKeepActualEventAndHandlerConversion()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed; public void Subscribe(Handler handler) { Changed += handler; Changed -= handler; } } }";
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"), requireSubscriptions: true);
    }

    [TestCase("using System; namespace Example { public class C { public event global::System.Action? Changed; } }")]
    [TestCase("namespace Example { public delegate void Handler<T>(); public class C { public event global::Example.Handler<int>? Changed; } }")]
    [TestCase("namespace Example { public delegate void Handler(); public interface I { event Handler? Changed; } public class C : I { event global::Example.Handler? I.Changed { add {} remove {} } } }")]
    public void UnsupportedEventConstructionOrRoleRetainsSpelling(string source) => AssertRewrite(source, source);

    [TestCase("public event global::Example.D? Changed;")]
    [TestCase("public event global::Example.D? Changed { add {} remove {} }")]
    public void NullableNonDelegateEventsRetainActualCS0066(string declaration)
    {
        var source = "namespace Example { public class D {} public class C { " + declaration + " } }";
        AssertRewrite(source, source, invalidEvent: true);
    }

    [Test]
    public void GenericNullableEventReplacementRetainsActualDelegateContract()
    {
        const string source = "namespace Example { public delegate void Handler(); public delegate void Handler<T>(); public class C { public Handler Witness; public event global::Example.Handler<int>? Changed; } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var symbol = Events(compilation).Single();
        Assert.That(symbol.Type.TypeKind, Is.EqualTo(TypeKind.Delegate));
        Assert.That(symbol.Type.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
        Assert.That(((INamedTypeSymbol)symbol.Type).Arity, Is.EqualTo(1));
        AssertRewrite(source, source);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EventRuntimeAndNullableMetadataPreserveNullRaisingAndAccessors(bool accessor)
    {
        var body = accessor
            ? "private Handler? backing = null; public event global::Example.Handler? Changed { add { backing += value; } remove { backing -= value; } } public void Raise() => backing?.Invoke();"
            : "public event global::Example.Handler? Changed = null; public void Raise() => Changed?.Invoke();";
        var source = "namespace Example { public delegate void Handler(); public class C { public static int Count; " + body + " public static void Hit() { Count++; } } }";
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"), requireMetadata: true, requireRuntime: true);
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void DocumentationModeNonePreservesNullableEventImportBoundary(bool accessor, bool sameNamespace)
    {
        var tail = accessor ? " { add {} remove {} }" : ";";
        var source = sameNamespace
            ? "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed" + tail + " } }"
            : "using System; namespace Example { public class C { public Action Witness; public event global::System.Action? Changed" + tail + " } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.Handler", "Handler") : source, documentationMode: DocumentationMode.None);
    }

    [Test]
    public void MissingNullableEventRetainsActualErrorType()
    {
        const string source = "namespace Example { public class C { public event global::Missing.Handler? Changed; } }";
        AssertRewrite(source, source, missingType: true);
    }

    [Test]
    public void ArrayEventRetainsItsActualNonDelegateError()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler[] Changed; } }";
        AssertRewrite(source, source, invalidEvent: true);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NullableEventWrapperOrLeafAnnotationIsRetained(bool wrapper)
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed; } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single();
        var nullable = tree.GetRoot().DescendantNodes().OfType<NullableTypeSyntax>().Single();
        SyntaxNode target = wrapper ? nullable : nullable.ElementType;
        var annotation = new SyntaxAnnotation("opaque-event-type");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(target, target.WithAdditionalAnnotations(annotation)), tree.Options);
        compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void ActivatingScalarFieldDoesNotGrantEventImportPermission()
    {
        const string source = "using System; namespace Example { public class C { public global::System.Action Witness; public event global::System.Action? Changed; } }";
        AssertRewrite(source, source.Replace("global::System.Action Witness", "Action Witness"), allowHiddenUnusedRemoval: true);
    }

    [Test]
    public void MethodGroupSubscriptionUsesActualHandlerConversion()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed; private static void Hit() {} public void Subscribe() { Changed += Hit; Changed -= Hit; } } }";
        var compilation = Compile(source, NullableContextOptions.Enable); var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
        foreach (var assignment in tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            Assert.That(model.GetConversion(assignment.Right).IsMethodGroup, Is.True);
            Assert.That(((IMethodSymbol)model.GetSymbolInfo(assignment.Right).Symbol!).Name, Is.EqualTo("Hit"));
        }
        AssertRewrite(source, source.Replace("global::Example.Handler", "Handler"), requireSubscriptions: true);
    }

    private static CSharpCompilation Compile(string source, NullableContextOptions context, DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("NullableEventFixture", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: documentationMode))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context));
    }

    private static IEventSymbol[] Events(CSharpCompilation compilation)
    {
        var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
        var fields = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Select(n => model.GetDeclaredSymbol(n)).OfType<IEventSymbol>();
        var accessors = tree.GetRoot().DescendantNodes().OfType<EventDeclarationSyntax>().Select(n => model.GetDeclaredSymbol(n)!);
        return fields.Concat(accessors).ToArray();
    }

    private static void AssertRewrite(string source, string expected, NullableContextOptions context = NullableContextOptions.Enable,
        bool invalidEvent = false, bool requireSubscriptions = false, bool missingType = false,
        bool allowHiddenUnusedRemoval = false, bool requireMetadata = false, bool requireRuntime = false,
        DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var before = Compile(source, context, documentationMode); var tree = before.SyntaxTrees.Single();
        if (missingType)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246" or "CS0400"), Is.True);
            var element = tree.GetRoot().DescendantNodes().OfType<NullableTypeSyntax>().Single().ElementType;
            Assert.That(before.GetSemanticModel(tree).GetTypeInfo(element).Type!.TypeKind, Is.EqualTo(TypeKind.Error));
        }
        if (allowHiddenUnusedRemoval)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed), Is.True);
        }
        var events = Events(before);
        Assert.That(events.Length, Is.GreaterThan(0));
        if (invalidEvent)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS0066" && d.Severity == DiagnosticSeverity.Error), Is.True);
            Assert.That(events.All(e => e.Type.TypeKind != TypeKind.Delegate), Is.True);
        }
        else if (source != expected)
        {
            Assert.That(events.All(e => e.Type.TypeKind == TypeKind.Delegate && e.Type.NullableAnnotation == NullableAnnotation.Annotated), Is.True);
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        var after = Compile(result.ToFullString(), context, documentationMode);
        static string[] Contracts(CSharpCompilation c) => Events(c).Select(e =>
            $"{e.Name}|{e.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{e.Type.ContainingAssembly?.Identity}|{e.Type.NullableAnnotation}|{e.IsStatic}:{e.IsAbstract}:{e.IsVirtual}:{e.IsOverride}|{e.AddMethod?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{e.RemoveMethod?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}").ToArray();
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        static string[] Subscriptions(CSharpCompilation c)
        {
            var tree = c.SyntaxTrees.Single(); var model = c.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(n => model.GetOperation(n)).OfType<IEventAssignmentOperation>()
                .Select(a => $"{((IEventReferenceOperation)a.EventReference).Event.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}|{a.Adds}|{a.HandlerValue.Type!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}").ToArray();
        }
        if (requireSubscriptions)
        {
            Assert.That(Subscriptions(before).Length, Is.EqualTo(2));
        }
        Assert.That(Subscriptions(after), Is.EqualTo(Subscriptions(before)));
        string[] Diagnostics(IEnumerable<Diagnostic> ds) => ds
            .Where(d => !allowHiddenUnusedRemoval || d.Id != "CS8019" || d.Severity != DiagnosticSeverity.Hidden || d.IsSuppressed)
            .Select(d => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}").OrderBy(x => x).ToArray();
        static int HiddenUnused(IEnumerable<Diagnostic> ds) => ds.Count(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
        Assert.That(HiddenUnused(after.GetDiagnostics()), Is.LessThanOrEqualTo(HiddenUnused(before.GetDiagnostics())));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.EqualTo(!invalidEvent && !missingType), string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(HiddenUnused(bEmit.Diagnostics), Is.LessThanOrEqualTo(HiddenUnused(aEmit.Diagnostics)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
        if (requireMetadata)
        {
            static string[] Metadata(byte[] bytes)
            {
                var assembly = Assembly.Load(bytes); var context = new NullabilityInfoContext();
                return assembly.GetTypes().SelectMany(t => t.GetEvents(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)).Select(e =>
                {
                    var info = context.Create(e);
                    Assert.That(info.ReadState, Is.EqualTo(NullabilityState.Nullable));
                    return $"{e.Name}|{e.EventHandlerType!.FullName}|{info.ReadState}:{info.WriteState}|{e.AddMethod!.GetParameters().Single().ParameterType.FullName}|{e.RemoveMethod!.GetParameters().Single().ParameterType.FullName}";
                }).ToArray();
            }
            Assert.That(Metadata(b.ToArray()), Is.EqualTo(Metadata(a.ToArray())));
        }
        if (requireRuntime)
        {
            static int Exercise(byte[] bytes)
            {
                var type = Assembly.Load(bytes).GetType("Example.C")!; var instance = Activator.CreateInstance(type);
                var eventInfo = type.GetEvent("Changed")!; var raise = type.GetMethod("Raise")!; var count = type.GetField("Count")!;
                raise.Invoke(instance, null); Assert.That(count.GetValue(null), Is.EqualTo(0));
                var handler = Delegate.CreateDelegate(eventInfo.EventHandlerType!, type.GetMethod("Hit")!);
                eventInfo.AddEventHandler(instance, handler); raise.Invoke(instance, null);
                Assert.That(count.GetValue(null), Is.EqualTo(1));
                eventInfo.RemoveEventHandler(instance, handler); raise.Invoke(instance, null);
                return (int)count.GetValue(null)!;
            }
            Assert.That(Exercise(a.ToArray()), Is.EqualTo(1));
            Assert.That(Exercise(b.ToArray()), Is.EqualTo(1));
        }
    }
}
