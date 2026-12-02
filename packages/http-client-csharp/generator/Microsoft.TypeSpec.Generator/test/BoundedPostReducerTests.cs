// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Primitives;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
[NonParallelizable]
public class BoundedPostReducerTests
{
    private static async Task<string> Generate(string source, bool bounded, bool disabled = false, bool custom = false, bool clearFlagAfterCreation = false, bool fallback = false)
    {
        var old = Environment.GetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION");
        var oldFallback = Environment.GetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION_FALLBACK");
        try
        {
            Environment.SetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION", bounded ? "true" : null);
            Environment.SetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION_FALLBACK", fallback ? "true" : null);
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(p => MetadataReference.CreateFromFile(p));
            MockHelpers.LoadMockGenerator(configuration: disabled ? "{\"disable-roslyn-reduce\":true}" : null,
                additionalMetadataReferences: references);
            if (custom)
            {
                CodeModelGenerator.Instance.AddRewriter(new ModelCheckingRewriter());
            }
            GeneratedCodeWorkspace.Initialize();
            var workspace = await GeneratedCodeWorkspace.Create(false);
            if (clearFlagAfterCreation)
            {
                Environment.SetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION", null);
                Environment.SetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION_FALLBACK", null);
            }
            await workspace.AddGeneratedFile(new CodeFile(source, "C.cs"));
            await foreach (var file in workspace.GetGeneratedFilesAsync())
            {
                if (file.Name == "C.cs")
                {
                    return file.Text;
                }
            }
            throw new InvalidOperationException("Generated C.cs was not returned.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION", old);
            Environment.SetEnvironmentVariable("TYPESPEC_BOUNDED_POST_REDUCTION_FALLBACK", oldFallback);
        }
    }

    private sealed class ModelCheckingRewriter : LibraryRewriter
    {
        public override SyntaxNode? VisitCompilationUnit(CompilationUnitSyntax node)
        {
            Assert.That(SemanticModel, Is.Not.Null);
            Assert.That(SemanticModel!.GetDeclaredSymbol(node.DescendantNodes().OfType<ClassDeclarationSyntax>().Single()), Is.Not.Null);
            return base.VisitCompilationUnit(node);
        }
    }

    [Test]
    public async Task CustomRewritersKeepExistingSimplifierPath()
    {
        const string source = "using System; namespace Example { class C { public global::System.Uri Value; } }";
        StringAssert.Contains("public Uri Value", await Generate(source, true, custom: true));
    }

    [Test]
    public async Task OptInIsCapturedWhenWorkspaceIsCreated()
    {
        // The original scalar-field fixture is retained as a Task02 positive.
        // A still-unsupported generic jagged wrapper distinguishes bounded from native output.
        const string source = "using System; namespace Example { class C { public global::System.Tuple<Uri>[][] Value; } }";
        StringAssert.Contains("public global::System.Tuple<Uri>[][] Value", await Generate(source, true, clearFlagAfterCreation: true));
    }

    [TestCase("using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }")]
    public async Task ImportedFieldUsesCurrentWorkspaceModelAndMatchesRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        StringAssert.Contains("public Uri Value", candidate);
        Assert.That(candidate, Is.EqualTo(reference));
    }

    [TestCase("namespace Example { public class D {} public class C { public global::Example.D Value { get; set; } } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public Uri Witness { get; set; } public global::System.Uri Value { get; set; } } }")]
    public async Task PropertyTypeUsesCurrentWorkspaceModelAndMatchesRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [TestCase("namespace Example { public class D {} public class C { public global::Example.D M(global::Example.D value) => value; } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public Uri Witness; public global::System.Uri M(global::System.Uri value) => value; } }")]
    public async Task MemberSignatureUsesCurrentWorkspaceModelAndMatchesRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [TestCase("namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public Action Witness; public event global::System.EventHandler Changed { add {} remove {} } } }")]
    public async Task EventTypeUsesCurrentWorkspaceModelAndMatchesRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D value) {} } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public Uri Witness; } public delegate global::System.Uri Mapper(global::System.Uri value); }")]
    public async Task ConstructorAndDelegateTypesUseCurrentWorkspaceModelAndMatchRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [TestCase("using System; namespace Example { public class C { public C(global::System.Uri value) {} } }")]
    [TestCase("using System; namespace Example { public class C { public delegate global::System.Uri Mapper(global::System.Uri value); } }")]
    public async Task CustomConstructorAndDelegateRewritersKeepLegacySimplifierPath(string source)
    {
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D value) {} } }")]
    [TestCase("namespace Example { public class D {} public delegate global::Example.D Mapper(global::Example.D value); }")]
    public async Task DisabledConstructorAndDelegateReductionPreservesSource(string source)
    {
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase("public class D {} public class C { public global::D Value; }")]
    [TestCase("public class D {} public class C { public global::D M(global::D value) => value; }")]
    public async Task GlobalNamespaceTypesMatchRoslynInWorkspace(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task CustomGlobalNamespaceRewriterKeepsLegacySimplifierPath()
    {
        const string source = "public class C { public global::C Value; }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledGlobalNamespaceReductionPreservesSource()
    {
        const string source = "public class D {} public class C { public global::D Value; }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase("namespace Example { public class D {} public class C<T> : global::Example.D where T : global::Example.D {} }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C : global::System.Exception { public Action Witness; } }")]
    public async Task InheritanceTypesUseCurrentWorkspaceModelAndMatchRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task CustomInheritanceRewriterKeepsLegacySimplifierPath()
    {
        const string source = "using System; namespace Example { public class C : global::System.Exception {} }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledInheritanceReductionPreservesSource()
    {
        const string source = "namespace Example { public class D {} public class C<T> : global::Example.D where T : global::Example.D {} }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase("namespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; } }")]
    [TestCase("namespace Example { namespace Empty {} public class D {} public class C { public static implicit operator global::Example.D(global::Example.C value) => null; } }")]
    public async Task OperatorSignaturesUseCurrentWorkspaceModelAndMatchRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task CustomOperatorRewriterKeepsLegacySimplifierPath()
    {
        const string source = "namespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledOperatorReductionPreservesSource()
    {
        const string source = "namespace Example { public class C { public static global::Example.C operator +(global::Example.C left, global::Example.C right) => left; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase("namespace Example { public class D {} public class C { public D M() { global::Example.D value = null; return value; } } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public Uri Witness; public Uri M() { global::System.Uri value = null; return value; } } }")]
    public async Task OrdinaryMethodLocalTypesUseCurrentWorkspaceModelAndMatchRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task CustomLocalRewriterKeepsLegacySimplifierPath()
    {
        const string source = "namespace Example { public class C { public C M() { global::Example.C value = null; return value; } } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledLocalReductionPreservesSource()
    {
        const string source = "namespace Example { public class D {} public class C { public D M() { global::Example.D value = null; return value; } } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[] Value; } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public Uri Witness; public global::System.Uri[] Value { get; set; } } }")]
    public async Task ArrayDeclarationTypesUseCurrentWorkspaceModelAndMatchRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task CustomArrayRewriterKeepsLegacySimplifierPath()
    {
        const string source = "namespace Example { public class C { public global::Example.C[] Value; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledArrayReductionPreservesSource()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D[] Value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task NullableReferencePreservesDeclaredAnnotationInDisabledWorkspaceContext()
    {
        // Roslyn 4.8 Simplifier drops '?' in this workspace's disabled nullable context.
        // Keep the original literal fixture, but preserve its actual annotated contract
        // and diagnostics instead of using that lossy spelling as a golden output.
        const string source = "namespace Example { public class D {} public class C { public global::Example.D? Value; } }";
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(source.Replace("global::Example.D", "D")));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        CSharpCompilation Compile(string text) => CSharpCompilation.Create("NullableWorkspaceFixture",
            [CSharpSyntaxTree.ParseText(text)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));
        var before = Compile(source);
        var after = Compile(candidate);
        static ITypeSymbol MemberType(CSharpCompilation compilation) =>
            ((IFieldSymbol)compilation.GetTypeByMetadataName("Example.C")!.GetMembers("Value").Single()).Type;
        Assert.That(MemberType(before).NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
        Assert.That(MemberType(after).NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
        Assert.That(MemberType(after).ToDisplayString(), Is.EqualTo(MemberType(before).ToDisplayString()));
        static string Diagnostic(Diagnostic d) => $"{d.Id}|{d.Severity}|{d.IsSuppressed}|{d.GetMessage()}";
        Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8632"), Is.True);
        Assert.That(after.GetDiagnostics().Select(Diagnostic).OrderBy(x => x), Is.EqualTo(before.GetDiagnostics().Select(Diagnostic).OrderBy(x => x)));
        using var a = new MemoryStream(); using var b = new MemoryStream();
        var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.True);
        Assert.That(bEmit.Success, Is.True);
        Assert.That(bEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x), Is.EqualTo(aEmit.Diagnostics.Select(Diagnostic).OrderBy(x => x)));
    }

    [TestCase("using System; namespace Empty {} namespace Example { public class C { public DateTime Witness; public global::System.DateTime? Value { get; set; } } }")]
    public async Task NullableDeclarationUsesCurrentWorkspaceModelAndMatchesRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
        Assert.That(candidate, Does.Contain("?"));
    }

    [Test]
    public async Task CustomNullableRewriterKeepsLegacySimplifierPath()
    {
        const string source = "namespace Example { public class C { public global::Example.C? Value; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledNullableReductionPreservesSource()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D? Value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AdoptedBodyProfileUsesCurrentWorkspaceWithoutChangingObservedText(bool captured)
    {
        var source = "using System; namespace Example { public class Clock { public object M(object value) { global::System.Exception seed = default; return " +
            (captured ? "Capture" : "Pass") + "(typeof(global::System.Exception)); } " +
            (captured ? "private static string Capture(object value, [global::System.Runtime.CompilerServices.CallerArgumentExpression(\"value\")] string text = \"\") => text;" : "private object Pass(object value) => value;") + " } }";
        var expected = source.Replace("global::System.Exception seed", "Exception seed");
        if (!captured)
        {
            expected = expected.Replace("typeof(global::System.Exception)", "typeof(Exception)");
        }
        Assert.That(await Generate(source, true), Is.EqualTo(expected));
    }

    [Test]
    public async Task CustomBodyRewriterKeepsExistingSimplifierPath()
    {
        const string source = "using System; namespace Example { public class Clock { public object M(object value) { global::System.Exception seed = default; return Pass(typeof(global::System.Exception)); } private object Pass(object value) => value; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::System.Exception"));
    }

    [Test]
    public async Task DisabledBodyReductionPreservesOriginalSource()
    {
        const string source = "using System; namespace Example { public class Clock { public object M(object value) { global::System.Exception seed = default; return Pass(typeof(global::System.Exception)); } private object Pass(object value) => value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[] M(global::Example.D[] value) => value; } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public DateTime Witness; public global::System.DateTime? M(global::System.DateTime? value) => value; } }")]
    public async Task ConstructedMethodSignatureUsesCurrentWorkspaceAndMatchesRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task CustomConstructedMethodRewriterKeepsNativeRoute()
    {
        const string source = "namespace Example { public class C { public global::Example.C[] M(global::Example.C[] value) => value; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledConstructedMethodReductionRetainsSource()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D? M(global::Example.D? value) => value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [TestCase("namespace Example { public class D {} public class C { public C(global::Example.D[] value) {} } }")]
    [TestCase("using System; namespace Empty {} namespace Example { public class C { public DateTime Witness; } public delegate global::System.DateTime? Factory(global::System.DateTime? value); }")]
    public async Task ConstructedConstructorAndDelegateUseCurrentWorkspaceAndMatchRoslyn(string source)
    {
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task CustomConstructedConstructorRetainsNativeRoute()
    {
        const string source = "namespace Example { public class C { public C(global::Example.C? value) {} } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledConstructedCallableReductionPreservesSource()
    {
        const string source = "namespace Example { public class D {} public delegate global::Example.D[] Factory(global::Example.D[] value); }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task ConstructedLocalUsesCurrentWorkspaceAndMatchesRoslyn()
    {
        const string source = "namespace Example { public class D {} public class C { public object M() { global::Example.D[] value = null; return value; } } }";
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task NullableEventUsesCurrentWorkspaceAndRetainsExplicitQuestionMark()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed; } }";
        Assert.That(await Generate(source, true), Is.EqualTo(source.Replace("global::Example.Handler", "Handler")));
    }

    [Test]
    public async Task CustomLocalWrapperRewriterKeepsNativeRoute()
    {
        const string source = "namespace Example { public class C { public object M() { global::Example.C[] value = null; return value; } } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledNullableEventReductionRetainsSource()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler? Changed; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task ConstructedOperatorUsesCurrentWorkspaceAndMatchesRoslyn()
    {
        const string source = "namespace Empty {} namespace Example { public class D {} public class C { public static global::Example.D[] operator +(C left, global::Example.D[] right) => right; } }";
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
        Assert.That(candidate, Does.Not.Contain("global::"));
    }

    [Test]
    public async Task NullableConversionUsesCurrentWorkspaceAndPreservesQuestionMark()
    {
        const string source = "namespace Example { public class D {} public class C { public static implicit operator global::Example.D?(C value) => null; } }";
        Assert.That(await Generate(source, true), Is.EqualTo(source.Replace("global::Example.D", "D")));
    }

    [Test]
    public async Task CustomConstructedOperatorRetainsNativeRoute()
    {
        const string source = "namespace Example { public class C { public static global::Example.C[] operator -(C value) => null; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledConstructedOperatorReductionRetainsSource()
    {
        const string source = "namespace Example { public class D {} public class C { public static explicit operator global::Example.D[](C value) => null; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task SameNamespaceMetadataUsesCurrentWorkspaceNamespaceIdentity()
    {
        const string source = "namespace System { public class C { public global::System.DateTimeOffset Value; } }";
        var candidate = await Generate(source, true);
        StringAssert.Contains("public DateTimeOffset Value", candidate);
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
    }

    [Test]
    public async Task EscapedGlobalAliasUsageIsPreservedByWorkspace()
    {
        const string source = "using @global = Other; namespace Other.Example { public class D {} public class C { public @global::Example.D Value; } }";
        Assert.That(await Generate(source, true), Is.EqualTo(source));
    }

    [Test]
    public async Task CustomEventRewriterKeepsLegacySimplifierPath()
    {
        const string source = "using System; namespace Example { public class C { public event global::System.EventHandler Changed; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledEventReductionPreservesSource()
    {
        const string source = "namespace Example { public delegate void Handler(); public class C { public event global::Example.Handler Changed; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task CustomMethodRewriterKeepsLegacySimplifierPath()
    {
        const string source = "using System; namespace Example { public class C { public global::System.Uri M(global::System.Uri value) => value; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledMethodReductionPreservesSource()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D M(global::Example.D value) => value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task CustomPropertyRewriterKeepsLegacySimplifierPath()
    {
        const string source = "using System; namespace Example { public class C { public global::System.Uri Value { get; set; } } }";
        StringAssert.Contains("public Uri Value", await Generate(source, true, custom: true));
    }

    [Test]
    public async Task DisabledPropertyReductionPreservesSource()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D Value { get; set; } } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task DisabledImportedFieldReductionPreservesSource()
    {
        const string source = "using System; namespace Example { public class C { public Uri Witness; public global::System.Uri Value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task SameNamespaceFieldMatchesRoslynReference()
    {
        const string source = "namespace Example { class D {} class C { public global::Example.D Value; } }";
        var reference = await Generate(source, false);
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(reference));
        StringAssert.Contains("public D Value", candidate);
    }

    [Test]
    public async Task TypeParameterCollisionRetainsQualification()
    {
        const string source = "namespace Example { class D {} class C<D> { public global::Example.D Value; } }";
        var candidate = await Generate(source, true);
        StringAssert.Contains("global::Example.D Value", candidate);
    }

    [Test]
    public async Task NormalImportFieldActivatesExistingImportAndMatchesRoslyn()
    {
        // Preserve the exact original unused-import fixture as a supported positive.
        const string source = "using System; namespace Example { class C { public global::System.Uri Value; } }";
        var reference = await Generate(source, false);
        StringAssert.Contains("public Uri Value", reference);
        var candidate = await Generate(source, true);
        StringAssert.Contains("public Uri Value", candidate);
        Assert.That(candidate, Is.EqualTo(reference));
        StringAssert.Contains("using System;", candidate);
    }

    [Test]
    public async Task HistoricalUnusedGenericPropertiesActivateOnlyTheirOuterNames()
    {
        const string source = "using System; using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.List<global::System.DateTimeOffset> First => default; public global::System.Collections.Generic.List<System.DateTimeOffset> Second => default; } }";
        Assert.That(await Generate(source, true), Is.EqualTo(source.Replace("global::System.Collections.Generic.", "")));
    }

    [Test]
    public async Task UnusedGenericFieldUsesCurrentModelAfterEmptyNamespaceRemoval()
    {
        const string source = "using System.Collections.Generic; namespace Empty {} namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        var candidate = await Generate(source, true);
        Assert.That(candidate, Does.Contain("public List<int> Value"));
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
    }

    [Test]
    public async Task CustomUnusedGenericPropertyKeepsNativeRoute()
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<C> Value { get; set; } } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledUnusedGenericPropertyKeepsExactSource()
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value { get; set; } } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task StaticMemberReceiverUsesCurrentModelAndMatchesNative()
    {
        const string source = "#nullable disable\nusing System.Text.Json; namespace Empty {} namespace Example { public class C { public object M(string value) => global::System.Text.Json.JsonDocument.Parse(value); } }";
        var candidate = await Generate(source, true);
        Assert.That(candidate, Does.Contain("JsonDocument.Parse(value)"));
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
    }

    [Test]
    public async Task HybridFallbackReducesRemainingUnsupportedFormsToMatchNative()
    {
        const string source = "#nullable disable\nusing System; namespace Example { class C { public global::System.Tuple<Uri>[][] Value; } }";
        var reference = await Generate(source, false);
        Assert.That(reference, Does.Contain("public Tuple<Uri>[][] Value"));
        var boundedOnly = await Generate(source, true, fallback: false);
        Assert.That(boundedOnly, Does.Contain("public global::System.Tuple<Uri>[][] Value"));
        var hybrid = await Generate(source, true, fallback: true);
        Assert.That(hybrid, Is.EqualTo(reference));
    }

    [Test]
    public async Task DisabledReductionOverridesHybridFallback()
    {
        const string source = "using System; namespace Example { class C { public global::System.Tuple<Uri>[][] Value; } }";
        Assert.That(await Generate(source, true, disabled: true, fallback: true), Is.EqualTo(source));
    }

    [Test]
    public async Task GenericMethodSignatureUsesCurrentModelAndMatchesNative()
    {
        const string source = "namespace Empty {} namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M(global::Example.Box<int> value) => value; } }";
        var candidate = await Generate(source, true);
        Assert.That(candidate, Does.Contain("public Box<int> M(Box<int> value)"));
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
    }

    [Test]
    public async Task GenericMethodKeepsItsOwnQualifiedArgumentSpelling()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<global::System.String> M(global::Example.Box<System.String> value) => null; } }";
        Assert.That(await Generate(source, true), Is.EqualTo(source.Replace("global::Example.Box", "Box")));
    }

    [Test]
    public async Task CustomGenericMethodRetainsNativeRoute()
    {
        const string source = "namespace Example { public class C { public global::System.Tuple<C> M(global::System.Tuple<C> value) => value; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledGenericMethodReductionKeepsExactSource()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M(global::Example.Box<int> value) => value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task OriginalImportedGenericFieldUsesCurrentWorkspaceAndMatchesNative()
    {
        const string source = "using System; namespace Example { class C { public global::System.Tuple<Uri> Value; } }";
        var candidate = await Generate(source, true);
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
        Assert.That(candidate, Does.Contain("public Tuple<Uri> Value"));
    }

    [Test]
    public async Task GenericPropertyRetainsItsOwnArgumentQualification()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<global::System.String> Value { get; set; } } }";
        Assert.That(await Generate(source, true), Is.EqualTo(source.Replace("global::Example.Box", "Box")));
    }

    [Test]
    public async Task CustomGenericFieldRetainsNativeRoute()
    {
        const string source = "using System; namespace Example { public class C { public global::System.Tuple<C> Value; } }";
        Assert.That(await Generate(source, true, custom: true), Does.Not.Contain("global::"));
    }

    [Test]
    public async Task DisabledGenericFieldReductionRetainsSource()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> Value; } }";
        Assert.That(await Generate(source, true, disabled: true), Is.EqualTo(source));
    }

    [Test]
    public async Task UnsupportedImportedGenericFieldDoesNotUseGeneralSimplifier()
    {
        const string source = "using System; namespace Example { class C { public global::System.Tuple<Uri>[][] Value; } }";
        var reference = await Generate(source, false);
        StringAssert.Contains("public Tuple<Uri>[][] Value", reference);
        var candidate = await Generate(source, true);
        StringAssert.Contains("public global::System.Tuple<Uri>[][] Value", candidate);
    }

    [TestCase("using D = Example.D; namespace Example { class D {} class C { public global::Example.D Value; } }")]
    [TestCase("namespace Example { class D {} class C { class D {} public global::Example.D Value; } }")]
    [TestCase("namespace Example { class D<T> {} class C { public global::Example.D<int>[][] Value; } }")]
    [TestCase("namespace Example { class C { public global::Example.Unknown Value; } }")]
    [TestCase("namespace Example { class D {} class C { public global::Example./*keep*/D Value; } }")]
    [TestCase("#define X\nnamespace Example { class D {} class C { public global::Example.D Value; } }")]
    public async Task UnsupportedFormsRetainOriginalSpelling(string source)
    {
        Assert.That(await Generate(source, true), Is.EqualTo(source));
    }

    [Test]
    public async Task KeywordTypeIsEscaped()
    {
        const string source = "namespace Example { class @class {} class C { public global::Example.@class Value; } }";
        var candidate = await Generate(source, true);
        StringAssert.Contains("public @class Value", candidate);
        Assert.That(candidate, Is.EqualTo(await Generate(source, false)));
    }

    private static CSharpCompilation Compile(SyntaxTree tree)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("Bounded", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Test]
    public void DirectReductionPreservesBindingAndDiagnostics()
    {
        var tree = CSharpSyntaxTree.ParseText("namespace Example { class D {} class C { public global::Example.D Value; } }");
        var original = Compile(tree);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), original.GetSemanticModel(tree));
        var reducedTree = CSharpSyntaxTree.Create((CSharpSyntaxNode)result);
        var reduced = Compile(reducedTree);
        Assert.That(result.ToFullString(), Does.Contain("public D Value"));
        static string[] Diagnostics(CSharpCompilation c) => c.GetDiagnostics()
            .Select(d => $"{d.Id}|{d.Severity}|{d.GetMessage()}").OrderBy(x => x).ToArray();
        Assert.That(Diagnostics(reduced), Is.EqualTo(Diagnostics(original)));
        var before = (IFieldSymbol)original.GetSemanticModel(tree).GetDeclaredSymbol(tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single())!;
        var after = (IFieldSymbol)reduced.GetSemanticModel(reducedTree).GetDeclaredSymbol(reducedTree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single())!;
        Assert.That(after.Type.ToDisplayString(), Is.EqualTo(before.Type.ToDisplayString()));
        Assert.That(after.Type.TypeKind, Is.EqualTo(before.Type.TypeKind));
    }

    [Test]
    public void MismatchedModelIsRejected()
    {
        var left = CSharpSyntaxTree.ParseText("class C {}");
        var right = CSharpSyntaxTree.ParseText("class C {}");
        Assert.Throws<ArgumentException>(() => BoundedPostReducer.Reduce(left.GetRoot(), Compile(right).GetSemanticModel(right)));
    }

    [Test]
    public void DescendantAnnotationIsNotLost()
    {
        var tree = CSharpSyntaxTree.ParseText("namespace Example { class D {} class C { public global::Example.D Value; } }");
        var root = tree.GetRoot();
        var prefix = root.DescendantNodes().OfType<AliasQualifiedNameSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-test");
        tree = (CSharpSyntaxTree)tree.WithRootAndOptions(root.ReplaceNode(prefix, prefix.WithAdditionalAnnotations(annotation)), tree.Options);
        root = tree.GetRoot();
        var result = BoundedPostReducer.Reduce(root, Compile(tree).GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(root.ToFullString()));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task RemovalUsesCurrentSemanticModel()
    {
        const string source = "namespace Empty {} namespace Example { class D {} class C { public global::Example.D Value; } }";
        StringAssert.Contains("public D Value", await Generate(source, true));
    }

    [Test]
    public async Task DisabledReductionPreservesOriginalText()
    {
        const string source = "namespace Example { class D {} class C { public global::Example.D Value; } }";
        Assert.That(await Generate(source, true, true), Is.EqualTo(source));
    }
}
