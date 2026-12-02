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
public class MethodGenericTypeReductionTests
{
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int> M(global::Example.D<int> value) => value; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M() => null; } }", "global::Example.Box", "Box")]
    public void OriginalDirectGenericMethodLiteralsBecomeRequiredPositives(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void ReferenceAndValueGenericSlotsPreserveNestedAnnotations(NullableContextOptions context)
    {
        const string source = "namespace Example { public class Box<T> {} public struct Value<T> {} public class C { public global::Example.Box<string?> M(global::Example.Box<string?> value, global::Example.Value<string?[]> other) => value; } }";
        AssertRewrite(source, source.Replace("global::Example.", ""), context);
    }

    [Test]
    public void UsedImportKeepsEachOccurrenceArgumentQualificationAndEscapedToken()
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public List<int> Witness; public global::System.Collections.Generic.@List<global::System.String> M(global::System.Collections.Generic.List<System.String> value) => null; } }";
        AssertRewrite(source, source.Replace("global::System.Collections.Generic.", ""));
    }

    [Test]
    public void ActualSelectedGenericMethodAndOptionalDefaultRemainBound()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<T> M<T>(global::Example.Box<T> value = default(global::Example.Box<T>)) => value; public Box<int> Use() => M<int>(); } }";
        var expected = source.Replace("global::Example.Box<T> M", "Box<T> M").Replace("global::Example.Box<T> value", "Box<T> value");
        AssertRewrite(source, expected, requireCall: true);
    }

    [TestCase("using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> M() => null; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<int>[] M(global::Example.Box<int>[] value) => value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<int>? M(global::Example.Box<int>? value) => value; } }")]
    [TestCase("namespace Example { public class Outer { public class Box<T> {} } public class C { public global::Example.Outer.Box<int> M() => null; } }")]
    [TestCase("using Box = Example.Box<int>; namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M() => null; } }")]
    [TestCase("namespace Example { public class Box<T> {} public interface I { Box<int> M(Box<int> value); } public class C : I { global::Example.Box<int> I.M(global::Example.Box<int> value) => value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public object M() { global::Example.Box<int> Local(global::Example.Box<int> value) => value; return null; } } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box</* keep */int> M() => null; } }")]
    public void UnsupportedSignatureOwnersWrappersAndImportPoliciesRetainSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void RefReturnWrapperStaysWhileIndependentGenericParameterCanShorten()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { private Box<int> _value; public ref global::Example.Box<int> M(global::Example.Box<int> other) => ref _value; } }";
        AssertRewrite(source, source.Replace("global::Example.Box<int> other", "Box<int> other"));
    }

    [Test]
    public void InvalidReturnConstraintRetainsOnlyItsSlot()
    {
        const string source = "namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<int> M(global::Example.Box<string> value) => null; } }";
        AssertRewrite(source, source.Replace("global::Example.Box<string>", "Box<string>"), errorCode: "CS0452");
    }

    [Test]
    public void InvalidParameterConstraintDoesNotBlockLegalReturnOrSiblingParameter()
    {
        const string source = "namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<string> M(global::Example.Box<int> invalid, global::Example.Box<string> valid) => valid; } }";
        AssertRewrite(source, source.Replace("global::Example.Box<string>", "Box<string>"), errorCode: "CS0452");
    }

    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>[][] M(global::Example.D<int>[][] value) => value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<int>[][] M() => null; } }")]
    public void ReplacementMethodControlsRequireActualJaggedGenericSlots(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("ReplacementMethodGenericFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree); var syntax = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var method = model.GetDeclaredSymbol(syntax)!;
        foreach (var type in method.Parameters.Select(p => p.Type).Prepend(method.ReturnType))
        {
            Assert.That(type, Is.InstanceOf<IArrayTypeSymbol>());
            var outer = (IArrayTypeSymbol)type; Assert.That(outer.IsSZArray, Is.True);
            Assert.That(outer.ElementType, Is.InstanceOf<IArrayTypeSymbol>());
            var inner = (IArrayTypeSymbol)outer.ElementType; Assert.That(inner.IsSZArray, Is.True);
            Assert.That(inner.ElementType, Is.InstanceOf<INamedTypeSymbol>());
            Assert.That(((INamedTypeSymbol)inner.ElementType).Arity, Is.EqualTo(1));
        }
        AssertRewrite(source, source);
    }

    [TestCase(NullableContextOptions.Disable, false)]
    [TestCase(NullableContextOptions.Warnings, false)]
    [TestCase(NullableContextOptions.Annotations, false)]
    [TestCase(NullableContextOptions.Enable, false)]
    [TestCase(NullableContextOptions.Disable, true)]
    [TestCase(NullableContextOptions.Warnings, true)]
    [TestCase(NullableContextOptions.Annotations, true)]
    [TestCase(NullableContextOptions.Enable, true)]
    public void EmittedClassAndStructGenericSignatureNullabilityAndRuntimeArePreserved(NullableContextOptions context, bool valueType)
    {
        var source = "namespace Example { public class Box<T> { public T Value; } public class C { public static global::Example.Box<string?> M(global::Example.Box<string?> value) => value; public static int Run() => M(new Box<string?> { Value = \"text\" }).Value!.Length; } }";
        if (valueType)
        {
            source = source.Replace("class Box", "struct Box");
        }
        AssertRewrite(source, source.Replace("global::Example.Box", "Box"), context, requireCall: true, inspectEmission: true);
    }

    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<Missing> M(global::Example.Box<string> value) => null; } }", "CS0246")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<string> M(global::Example.Box<global::System.Tuple<Missing>> invalid, global::Example.Box<string> valid) => valid; } }", "CS0246")]
    [TestCase("namespace Example { public class Box<T> {} public ref struct R {} public class C { public global::Example.Box<R> M(global::Example.Box<string> value) => default; } }", "CS0306")]
    [TestCase("namespace Example { public class Box<T> {} public ref struct R {} public class C { public global::Example.Box<string> M(global::Example.Box<R> invalid, global::Example.Box<string> valid) => valid; } }", "CS0306")]
    public void MissingAndRefLikeSlotsRetainOnlyTheirOwnErrors(string source, string diagnostic)
    {
        AssertRewrite(source, source.Replace("global::Example.Box<string>", "Box<string>"), errorCode: diagnostic);
    }

    [Test]
    public void UnrelatedBodyErrorDoesNotVetoValidSignatureSlots()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M(global::Example.Box<int> value) => missing; } }";
        AssertRewrite(source, source.Replace("global::Example.Box", "Box"), errorCode: "CS0103");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesSignatureImportBoundary(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M(global::Example.Box<int> value) => value; } }"
            : "using System.Collections.Generic; namespace Example { public class C { public List<int> Witness; public global::System.Collections.Generic.List<int> M(global::System.Collections.Generic.List<int> value) => value; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.Box", "Box") : source, documentationMode: DocumentationMode.None);
    }

    [Test]
    public void GenericFieldActivationDoesNotGrantMethodImportPermission()
    {
        const string source = "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Seed; public global::System.Collections.Generic.List<int> M(global::System.Collections.Generic.List<int> value) => value; } }";
        AssertRewrite(source, source.Replace("global::System.Collections.Generic.List<int> Seed", "List<int> Seed"), allowHiddenUnusedRemoval: true);
    }

    [Test]
    public void RefOutAndScopedInGenericParameterContractsArePreserved()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M(ref global::Example.Box<int> first, out global::Example.Box<int> second, scoped in global::Example.Box<int> third) { second = first; return first; } public Box<int> Use() { var value = new Box<int>(); return M(ref value, out var other, in value); } } }";
        AssertRewrite(source, source.Replace("global::Example.Box", "Box"), requireCall: true);
    }

    [Test]
    public void GenericMethodSignatureEditsPreserveActualCallerArgumentText()
    {
        const string source = "using System; using System.Runtime.CompilerServices; namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M(global::Example.Box<int> value) => Capture(() => new global::Example.Box<int>()); private static Box<int> Capture(Func<Box<int>> value, [CallerArgumentExpression(\"value\")] string text = null) => value(); } }";
        var expected = source.Replace("global::Example.Box<int> M", "Box<int> M").Replace("global::Example.Box<int> value", "Box<int> value");
        AssertRewrite(source, expected, requireCall: true, requiredCapture: "() => new global::Example.Box<int>()");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OpaqueArgumentAnnotationRetainsOnlyItsSelectedSlot(bool returnSlot)
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M(global::Example.Box<int> value) => value; } }";
        var tree = CSharpSyntaxTree.ParseText(source); var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var type = returnSlot ? method.ReturnType : method.ParameterList.Parameters.Single().Type!;
        var argument = type.DescendantNodes().OfType<GenericNameSyntax>().Single().TypeArgumentList.Arguments.Single();
        var annotation = new SyntaxAnnotation("opaque-generic-method-argument");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(argument, argument.WithAdditionalAnnotations(annotation)), tree.Options);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("AnnotatedMethodGenericFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream(); Assert.That(compilation.Emit(stream).Success, Is.True);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), compilation.GetSemanticModel(tree));
        var expected = returnSlot ? source.Replace("global::Example.Box<int> value", "Box<int> value") : source.Replace("global::Example.Box<int> M", "Box<int> M");
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    private static void AssertRewrite(string source, string expected, NullableContextOptions context = NullableContextOptions.Disable,
        string? errorCode = null, bool requireCall = false, bool inspectEmission = false, DocumentationMode documentationMode = DocumentationMode.Diagnose,
        bool allowHiddenUnusedRemoval = false, string? requiredCapture = null)
    {
        CSharpCompilation Compile(string text)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
            return CSharpCompilation.Create("MethodGenericFixture", [CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithDocumentationMode(documentationMode))], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context));
        }
        var before = Compile(source); var tree = before.SyntaxTrees.Single(); var model = before.GetSemanticModel(tree);
        foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            Assert.That(model.GetDeclaredSymbol(syntax), Is.InstanceOf<IMethodSymbol>());
            var method = model.GetDeclaredSymbol(syntax)!;
            Assert.That(method.Parameters.Length, Is.EqualTo(syntax.ParameterList.Parameters.Count));
            foreach (var parameter in syntax.ParameterList.Parameters)
            {
                var actual = model.GetDeclaredSymbol(parameter)!;
                Assert.That(SymbolEqualityComparer.Default.Equals(actual.ContainingSymbol, method), Is.True);
                Assert.That(SymbolEqualityComparer.IncludeNullability.Equals(actual.Type, method.Parameters[actual.Ordinal].Type), Is.True);
            }
        }
        static string Type(ITypeSymbol type) => type switch
        {
            INamedTypeSymbol named => $"{named.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{named.ContainingAssembly?.Identity}:{named.NullableAnnotation}<{string.Join(",", named.TypeArguments.Select(Type))}>",
            IArrayTypeSymbol array => $"array:{array.Rank}:{array.IsSZArray}:{array.NullableAnnotation}:{Type(array.ElementType)}",
            ITypeParameterSymbol parameter => $"parameter:{parameter.TypeParameterKind}:{parameter.Ordinal}:{parameter.ContainingSymbol.ToDisplayString()}:{parameter.NullableAnnotation}",
            _ => $"{type.TypeKind}:{type.ToDisplayString()}:{type.NullableAnnotation}"
        };
        static string Method(IMethodSymbol method) => $"{method.ContainingType.ToDisplayString()}:{method.MethodKind}:{method.MetadataName}:{method.Arity}:{method.ReturnsByRef}:{method.ReturnsByRefReadonly}:{Type(method.ReturnType)}|{string.Join(",", method.Parameters.Select(p => $"{p.Ordinal}:{p.RefKind}:{p.ScopedKind}:{p.IsOptional}:{p.IsParams}:{p.HasExplicitDefaultValue}:{(p.HasExplicitDefaultValue ? p.ExplicitDefaultValue : "") }:{Type(p.Type)}"))}";
        static string[] Contracts(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => Method(model.GetDeclaredSymbol(m)!)).ToArray();
        }
        static string[] Calls(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(syntax =>
            {
                Assert.That(model.GetOperation(syntax), Is.InstanceOf<IInvocationOperation>());
                var operation = (IInvocationOperation)model.GetOperation(syntax)!;
                return Method(operation.TargetMethod) + "|" + string.Join(",", operation.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.IsImplicit}:{a.ArgumentKind}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.OutConversion.IsIdentity}:{a.Value.ConstantValue.HasValue}:{a.Value.ConstantValue.Value}"));
            }).ToArray();
        }
        if (requireCall)
        {
            Assert.That(Calls(before), Is.Not.Empty);
        }
        if (requiredCapture is not null)
        {
            var syntax = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => i.Expression.ToString() == "Capture");
            Assert.That(model.GetOperation(syntax), Is.InstanceOf<IInvocationOperation>());
            var invocation = (IInvocationOperation)model.GetOperation(syntax)!;
            Assert.That(invocation.Arguments.Single(a => a.IsImplicit).Value.ConstantValue.Value, Is.EqualTo(requiredCapture));
        }
        if (errorCode is not null)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == errorCode && d.Severity == DiagnosticSeverity.Error), Is.True, string.Join(Environment.NewLine, before.GetDiagnostics()));
            var types = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().SelectMany(m => m.ParameterList.Parameters.Select(p => model.GetDeclaredSymbol(p)!.Type).Prepend(model.GetDeclaredSymbol(m)!.ReturnType)).OfType<INamedTypeSymbol>().ToArray();
            if (errorCode == "CS0452")
            {
                Assert.That(types.Any(t => t.Arity == 1 && t.TypeParameters.Single().HasReferenceTypeConstraint && t.TypeArguments.Single().IsValueType), Is.True);
            }
            if (errorCode == "CS0246")
            {
                static bool HasError(ITypeSymbol t) => t.TypeKind == TypeKind.Error || t is INamedTypeSymbol named && named.TypeArguments.Any(HasError);
                Assert.That(types.Any(HasError), Is.True);
            }
            if (errorCode == "CS0306")
            {
                Assert.That(types.Any(t => t.TypeArguments.Any(a => a is INamedTypeSymbol { IsRefLikeType: true })), Is.True);
            }
        }
        using var a = new MemoryStream(); var aEmit = before.Emit(a);
        Assert.That(aEmit.Success, Is.EqualTo(errorCode is null), string.Join(Environment.NewLine, aEmit.Diagnostics));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model); var after = Compile(result.ToFullString());
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        Assert.That(Calls(after), Is.EqualTo(Calls(before)));
        static string[] Arguments(SyntaxNode root) => root.DescendantNodes().OfType<GenericNameSyntax>().Select(n => n.TypeArgumentList.ToFullString()).ToArray();
        Assert.That(Arguments(result), Is.EqualTo(Arguments(tree.GetRoot())));
        static bool HiddenUnused(Diagnostic d) => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed;
        if (allowHiddenUnusedRemoval)
        {
            Assert.That(before.GetDiagnostics().Any(HiddenUnused), Is.True);
        }
        string[] Diagnostics(System.Collections.Generic.IEnumerable<Diagnostic> diagnostics) => diagnostics.Where(d => !allowHiddenUnusedRemoval || !HiddenUnused(d))
            .Select(d => $"{d.Id}:{d.Severity}:{d.IsSuppressed}:{d.GetMessage()}").OrderBy(x => x).ToArray();
        Assert.That(after.GetDiagnostics().Count(HiddenUnused), Is.LessThanOrEqualTo(before.GetDiagnostics().Count(HiddenUnused)));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var b = new MemoryStream(); var bEmit = after.Emit(b);
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Count(HiddenUnused), Is.LessThanOrEqualTo(aEmit.Diagnostics.Count(HiddenUnused)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
        if (inspectEmission)
        {
            static string Shape(System.Reflection.NullabilityInfo info) => $"{info.Type.FullName}:{info.ReadState}:{info.WriteState}[{string.Join(",", info.GenericTypeArguments.Select(Shape))}]";
            static string[] Inspect(byte[] bytes)
            {
                var type = Assembly.Load(bytes).GetType("Example.C")!; var nullable = new NullabilityInfoContext();
                Assert.That(type.GetMethod("Run")!.Invoke(null, null), Is.EqualTo(4));
                var method = type.GetMethod("M")!;
                var slots = method.GetParameters().Prepend(method.ReturnParameter).Select(nullable.Create).ToArray();
                Assert.That(slots.Length, Is.EqualTo(2));
                Assert.That(slots.All(s => s.GenericTypeArguments.Single().ReadState == NullabilityState.Nullable), Is.True);
                return slots.Select(Shape).ToArray();
            }
            Assert.That(Inspect(b.ToArray()), Is.EqualTo(Inspect(a.ToArray())));
        }
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
    }
}
