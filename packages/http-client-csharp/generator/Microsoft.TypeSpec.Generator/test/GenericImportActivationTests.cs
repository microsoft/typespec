// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class GenericImportActivationTests
{
    [TestCase("using System; using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.List<global::System.DateTimeOffset> First => default; public global::System.Collections.Generic.List<System.DateTimeOffset> Second => default; } }", "global::System.Collections.Generic.", "", "System.Collections.Generic")]
    [TestCase("using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.@List<int> Value => default; } }", "global::System.Collections.Generic.", "", "System.Collections.Generic")]
    [TestCase("using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.@List<int> Value; } }", "global::System.Collections.Generic.", "", "System.Collections.Generic")]
    [TestCase("using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }", "global::System.Collections.Generic.", "", "System.Collections.Generic")]
    [TestCase("using System; namespace Example { public class C { public global::System.Uri Seed; public global::System.Tuple<string> Value; } }", "global::System.", "", "System")]
    public void OriginalUnusedGenericImportLiteralsNeedNoArtificialWitness(string source, string qualified, string shortened, string importName)
    {
        AssertRewrite(source, source.Replace(qualified, shortened), requireHiddenImport: importName, removedImports: 1);
    }

    [TestCase(ReportDiagnostic.Warn, false)]
    [TestCase(ReportDiagnostic.Error, false)]
    [TestCase(ReportDiagnostic.Warn, true)]
    [TestCase(ReportDiagnostic.Error, true)]
    public void ActualTreeOrGlobalProviderUnusedDiagnosticIsPreserved(ReportDiagnostic severity, bool global)
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        AssertRewrite(source, source, provider: new ImportPolicy(severity, global), requiredSeverity: severity == ReportDiagnostic.Warn ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error);
    }

    [TestCase(ReportDiagnostic.Warn)]
    [TestCase(ReportDiagnostic.Error)]
    public void ActualCompilationUnusedDiagnosticIsPreserved(ReportDiagnostic severity)
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        AssertRewrite(source, source, reporting: severity, requiredSeverity: severity == ReportDiagnostic.Warn ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error);
    }

    [TestCase("using System.Collections.Generic; using Alias = System.String; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }")]
    [TestCase("using System.Collections.Generic; using static System.Math; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }")]
    [TestCase("global using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }")]
    [TestCase("using System.Collections.Generic; namespace Example { public class List<T> {} public class C { public global::System.Collections.Generic.List<int> Value; } }")]
    [TestCase("using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int>[] Value; } }")]
    [TestCase("using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> M() => null; } }")]
    public void ExistingAliasEnvironmentAndOtherRoleRetentionsRemain(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void DocumentationModeNoneDoesNotAuthorizeUnusedGenericImport()
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        AssertRewrite(source, source, documentationMode: DocumentationMode.None);
    }

    [TestCase("using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int>[][] Value; } }")]
    [TestCase("using System; using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.List<global::System.DateTimeOffset>[][] First => default; public global::System.Collections.Generic.List<System.DateTimeOffset>[][] Second => default; } }")]
    [TestCase("using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.@List<int>[][] Value; } }")]
    [TestCase("using System; namespace Example { public class C { public global::System.Uri Seed; public global::System.Tuple<string>[][] Value; } }")]
    public void ReplacementWrapperControlsRequireActualJaggedGenericContracts(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("ReplacementGenericImportFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree); var arrays = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().ToArray();
        Assert.That(arrays, Is.Not.Empty);
        foreach (var syntax in arrays)
        {
            Assert.That(model.GetTypeInfo(syntax).Type, Is.InstanceOf<IArrayTypeSymbol>());
            var outer = (IArrayTypeSymbol)model.GetTypeInfo(syntax).Type!;
            Assert.That(outer.IsSZArray, Is.True);
            Assert.That(outer.ElementType, Is.InstanceOf<IArrayTypeSymbol>());
            var inner = (IArrayTypeSymbol)outer.ElementType;
            Assert.That(inner.IsSZArray, Is.True);
            Assert.That(inner.ElementType, Is.InstanceOf<INamedTypeSymbol>());
            Assert.That(((INamedTypeSymbol)inner.ElementType).Arity, Is.EqualTo(1));
        }
        var scalarActivation = source.Contains("global::System.Uri Seed");
        AssertRewrite(source, source.Replace("global::System.Uri Seed", "Uri Seed"), requireHiddenImport: scalarActivation ? "System" : null, removedImports: scalarActivation ? 1 : 0);
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void ActivatedGenericDeclarationsPreserveEmittedNullableArgumentsAndRuntime(NullableContextOptions context)
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<string?> Field = new global::System.Collections.Generic.List<string?> { null, \"text\" }; public global::System.Collections.Generic.List<string?> Property { get; set; } = new global::System.Collections.Generic.List<string?>(); public static int Run() { var c = new C(); c.Property = c.Field; return c.Property[1].Length; } } }";
        AssertRewrite(source, source.Replace("public global::System.Collections.Generic.List", "public List"), requireHiddenImport: "System.Collections.Generic", removedImports: 1, context: context, inspectEmission: true);
    }

    [TestCase(ReportDiagnostic.Suppress)]
    [TestCase(ReportDiagnostic.Default)]
    public void SuppressionOrProviderPolicyCannotAuthorizeActivation(ReportDiagnostic reporting)
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        AssertRewrite(source, source, reporting: reporting, provider: reporting == ReportDiagnostic.Default ? new ImportPolicy(ReportDiagnostic.Default, false) : null);
    }

    [TestCase("using Alias = System.String; public class Other { public Alias Value; }")]
    [TestCase("namespace Other { using Alias = System.String; public class Holder { public Alias Value; } }")]
    public void AliasInAnotherDocumentVetoesGenericImportActivation(string additionalSource)
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        AssertRewrite(source, source, requireHiddenImport: "System.Collections.Generic", additionalSource: additionalSource);
    }

    [TestCase("using A; using B; namespace A { public class Box<T> {} } namespace B { public class Box<T> {} } namespace Example { public class C { public global::A.Box<int> Value; } }")]
    [TestCase("namespace Other { using System.Collections.Generic; } namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }")]
    public void AmbiguousOrSiblingImportsDoNotAuthorizeGenericActivation(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void DirectProofRequiresItsExplicitActivationOptIn()
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("DefaultGenericProofFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree); var declaration = tree.GetRoot().DescendantNodes().OfType<FieldDeclarationSyntax>().Single();
        var field = (IFieldSymbol)model.GetDeclaredSymbol(declaration.Declaration.Variables.Single())!;
        Assert.That(compilation.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed), Is.True);
        var proof = new GenericTypeNameReduction(tree.GetRoot(), model);
        Assert.That(proof.TryShorten(declaration.Declaration.Type, [field.Type], field.ContainingNamespace), Is.Null);
        Assert.That(proof.TryShorten(declaration.Declaration.Type, [field.Type], field.ContainingNamespace, allowUnusedNormalImport: true)?.ToString(), Is.EqualTo("List<int>"));
    }

    [Test]
    public void ActivatingGenericPropertyPreservesActualCapturedCreationTextAndOtherRoles()
    {
        const string source = "using System; using System.Collections.Generic; using System.Runtime.CompilerServices; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value { get; set; } = Capture(() => new global::System.Collections.Generic.List<int>()); private static global::System.Collections.Generic.List<int> Capture(Func<global::System.Collections.Generic.List<int>> value, [CallerArgumentExpression(\"value\")] string text = null) => value(); } }";
        AssertRewrite(source, source.Replace("public global::System.Collections.Generic.List", "public List"), requireHiddenImport: "System.Collections.Generic", removedImports: 1, requiredCapture: "() => new global::System.Collections.Generic.List<int>()");
    }

    private sealed class ImportPolicy(ReportDiagnostic severity, bool global) : SyntaxTreeOptionsProvider
    {
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) => GeneratedKind.Unknown;
        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = severity;
            return !global && diagnosticId == "CS8019";
        }
        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic value)
        {
            value = severity;
            return global && diagnosticId == "CS8019";
        }
    }

    private static void AssertRewrite(string source, string expected, string? requireHiddenImport = null, int removedImports = 0,
        ReportDiagnostic reporting = ReportDiagnostic.Default, SyntaxTreeOptionsProvider? provider = null,
        DiagnosticSeverity? requiredSeverity = null, DocumentationMode documentationMode = DocumentationMode.Diagnose,
        NullableContextOptions context = NullableContextOptions.Disable, bool inspectEmission = false, string? additionalSource = null, string? requiredCapture = null)
    {
        CSharpCompilation Compile(string text)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context)
                .WithSpecificDiagnosticOptions(new[] { new KeyValuePair<string, ReportDiagnostic>("CS8019", reporting) }).WithSyntaxTreeOptionsProvider(provider);
            var compilation = CSharpCompilation.Create("GenericImportFixture", [CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithDocumentationMode(documentationMode))], references, options);
            return additionalSource is null ? compilation : compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(additionalSource));
        }
        var before = Compile(source); var tree = before.SyntaxTrees.First(); var model = before.GetSemanticModel(tree);
        if (additionalSource is not null)
        {
            Assert.That(before.SyntaxTrees.Count(), Is.EqualTo(2));
            Assert.That(before.SyntaxTrees.Last().GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Any(u => u.Alias is not null), Is.True);
        }
        if (requiredCapture is not null)
        {
            var syntax = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => i.Expression.ToString() == "Capture");
            Assert.That(model.GetOperation(syntax), Is.InstanceOf<IInvocationOperation>());
            var invocation = (IInvocationOperation)model.GetOperation(syntax)!;
            Assert.That(invocation.Arguments.Single(a => a.IsImplicit).Value.ConstantValue.Value, Is.EqualTo(requiredCapture));
        }
        if (reporting == ReportDiagnostic.Suppress)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && !d.IsSuppressed), Is.False);
        }
        static bool Hidden(Diagnostic d) => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed;
        if (requireHiddenImport is not null)
        {
            var import = tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Single(u => u.Name!.ToString() == requireHiddenImport);
            Assert.That(before.GetDiagnostics().Any(d => Hidden(d) && d.Location.SourceTree == tree && import.Span.IntersectsWith(d.Location.SourceSpan)), Is.True);
        }
        if (requiredSeverity is { } severity)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == severity && !d.IsSuppressed), Is.True);
        }
        static string Type(ITypeSymbol type) => type switch
        {
            INamedTypeSymbol named => $"{named.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{named.ContainingAssembly?.Identity}:{named.NullableAnnotation}<{string.Join(",", named.TypeArguments.Select(Type))}>",
            IArrayTypeSymbol array => $"array:{array.Rank}:{array.IsSZArray}:{array.NullableAnnotation}:{Type(array.ElementType)}",
            _ => $"{type.TypeKind}:{type.ToDisplayString()}:{type.NullableAnnotation}"
        };
        static string[] Contracts(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.First(); var model = compilation.GetSemanticModel(tree); var result = new List<string>();
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(v => v.Parent?.Parent is FieldDeclarationSyntax))
            {
                Assert.That(model.GetDeclaredSymbol(syntax), Is.InstanceOf<IFieldSymbol>());
                var symbol = (IFieldSymbol)model.GetDeclaredSymbol(syntax)!; result.Add("field:" + symbol.Name + ":" + Type(symbol.Type));
            }
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>())
            {
                Assert.That(model.GetDeclaredSymbol(syntax), Is.InstanceOf<IPropertySymbol>());
                var symbol = (IPropertySymbol)model.GetDeclaredSymbol(syntax)!; result.Add("property:" + symbol.Name + ":" + Type(symbol.Type));
            }
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                Assert.That(model.GetDeclaredSymbol(syntax), Is.InstanceOf<IMethodSymbol>());
                var symbol = (IMethodSymbol)model.GetDeclaredSymbol(syntax)!; result.Add("method:" + symbol.Name + ":" + Type(symbol.ReturnType));
            }
            Assert.That(result, Is.Not.Empty);
            return result.ToArray();
        }
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model); var after = Compile(result.ToFullString());
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        static string[] Arguments(SyntaxNode root) => root.DescendantNodes().OfType<GenericNameSyntax>().Select(n => n.TypeArgumentList.ToFullString()).ToArray();
        Assert.That(Arguments(result), Is.EqualTo(Arguments(tree.GetRoot())));
        static string[] Operations(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.First(); var model = compilation.GetSemanticModel(tree); var result = new List<string>();
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                Assert.That(model.GetOperation(syntax), Is.InstanceOf<IInvocationOperation>());
                var operation = (IInvocationOperation)model.GetOperation(syntax)!;
                result.Add($"call:{operation.TargetMethod.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{string.Join(",", operation.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.IsImplicit}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.OutConversion.IsIdentity}:{a.Value.ConstantValue.HasValue}:{a.Value.ConstantValue.Value}"))}");
            }
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                Assert.That(model.GetOperation(syntax), Is.InstanceOf<IObjectCreationOperation>());
                var operation = (IObjectCreationOperation)model.GetOperation(syntax)!;
                Assert.That(operation.Constructor, Is.Not.Null);
                result.Add($"new:{Type(operation.Type!)}:{operation.Constructor!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{syntax.Type.ToFullString()}");
            }
            return result.ToArray();
        }
        Assert.That(Operations(after), Is.EqualTo(Operations(before)));
        Assert.That(result.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString()), Is.EqualTo(tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.ToFullString())));
        string[] Diagnostics(IEnumerable<Diagnostic> diagnostics) => diagnostics.Where(d => requireHiddenImport is null || !Hidden(d)).Select(d => $"{d.Id}:{d.Severity}:{d.IsSuppressed}:{d.GetMessage()}").OrderBy(x => x).ToArray();
        Assert.That(before.GetDiagnostics().Count(Hidden) - after.GetDiagnostics().Count(Hidden), Is.EqualTo(removedImports));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var a = new MemoryStream(); using var b = new MemoryStream(); var aEmit = before.Emit(a); var bEmit = after.Emit(b);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        Assert.That(bEmit.Success, Is.True, string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Count(Hidden), Is.LessThanOrEqualTo(aEmit.Diagnostics.Count(Hidden)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
        if (inspectEmission)
        {
            static string Shape(System.Reflection.NullabilityInfo info) => $"{info.Type.FullName}:{info.ReadState}:{info.WriteState}[{string.Join(",", info.GenericTypeArguments.Select(Shape))}]";
            static string[] Inspect(byte[] bytes)
            {
                var type = Assembly.Load(bytes).GetType("Example.C")!; var nullable = new NullabilityInfoContext();
                Assert.That(type.GetMethod("Run")!.Invoke(null, null), Is.EqualTo(4));
                var field = nullable.Create(type.GetField("Field")!); var property = nullable.Create(type.GetProperty("Property")!);
                Assert.That(field.GenericTypeArguments.Single().ReadState, Is.EqualTo(NullabilityState.Nullable));
                Assert.That(property.GenericTypeArguments.Single().ReadState, Is.EqualTo(NullabilityState.Nullable));
                return [Shape(field), Shape(property)];
            }
            Assert.That(Inspect(b.ToArray()), Is.EqualTo(Inspect(a.ToArray())));
        }
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
    }
}
