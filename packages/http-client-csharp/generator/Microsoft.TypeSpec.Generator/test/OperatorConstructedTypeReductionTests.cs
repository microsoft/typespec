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
public class OperatorConstructedTypeReductionTests
{
    [TestCase("public static global::Example.D[] operator -(C value) => null; public static D[] Use(C value) => -value;")]
    [TestCase("public static global::Example.D[] operator +(C left, global::Example.D[] right) => right; public static D[] Use(C left, D[] right) => left + right;")]
    [TestCase("public static global::Example.D[,] operator +(C left, global::Example.D[,] right) => right; public static D[,] Use(C left, D[,] right) => left + right;")]
    [TestCase("public static implicit operator global::Example.D[](C value) => null; public static D[] Use(C value) => value;")]
    [TestCase("public static explicit operator global::Example.D[,](C value) => null; public static D[,] Use(C value) => (D[,])value;")]
    [TestCase("public static implicit operator C(global::Example.D[] value) => null; public static C Use(D[] value) => value;")]
    public void ArrayOperatorAndConversionSlotsPreserveActualSelectedUse(string members)
    {
        var source = "namespace Example { public class D {} public class C { " + members + " } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), requireUse: true);
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void NullableReferenceOperatorContractsPreserveAllContexts(NullableContextOptions context)
    {
        const string source = "namespace Example { public class D {} public class C { public static global::Example.D? operator +(global::Example.C? left, global::Example.D? right) => right; public static D? Use(C? left, D? right) => left + right; } }";
        AssertRewrite(source, source.Replace("global::Example.", ""), context, requireUse: true, requireMetadata: true);
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void NullableConversionReturnAndParameterContractsPreserveAllContexts(NullableContextOptions context)
    {
        const string source = "namespace Example { public class D {} public class C { public static implicit operator global::Example.D?(C value) => null; public static explicit operator C(global::Example.D? value) => null; public static D? ToD(C value) => value; public static C ToC(D? value) => (C)value; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), context, requireUse: true, requireMetadata: true);
    }

    [Test]
    public void NullableValueConversionUsesAnAlreadyUsedImport()
    {
        const string source = "using System; namespace Example { public class C { public Action Witness; public static implicit operator global::System.DateTimeOffset?(C value) => default; public static DateTimeOffset? Use(C value) => value; } }";
        AssertRewrite(source, source.Replace("global::System.DateTimeOffset", "DateTimeOffset"), requireUse: true);
    }

    [TestCase("namespace Example { public class D {} public class C { public static implicit operator global::Example.D[][](C value) => null; } }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public static implicit operator global::Example.D<int>?(C value) => null; } }")]
    [TestCase("using D = Example.D; namespace Example { public class D {} public class C { public static implicit operator global::Example.D[](C value) => null; } }")]
    [TestCase("using System; namespace Example { public class C { public static implicit operator global::System.DateTimeOffset?(C value) => default; } }")]
    [TestCase("namespace Example { public class D {} public class C { public static implicit operator global::Example./*keep*/D[](C value) => null; } }")]
    [TestCase("#define X\nnamespace Example { public class D {} public class C { public static implicit operator global::Example.D[](C value) => null; } }")]
    [TestCase("namespace Example { public class D {} public class C { public static D[] Cast(object value) => (global::Example.D[])value; } }")]
    public void UnsupportedWrapperShapesAndExecutableCastsRetainSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void OpaqueWrapperAnnotationIsRetained()
    {
        const string source = "namespace Example { public class D {} public class C { public static implicit operator global::Example.D[](C value) => null; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var type = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().Single();
        var annotation = new SyntaxAnnotation("opaque-constructed-operator-type");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(type, type.WithAdditionalAnnotations(annotation)), tree.Options);
        var before = Compile(tree, NullableContextOptions.Disable);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), before.GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [Test]
    public void CheckedOperatorAndConversionIdentitiesAndRuntimeRemainDistinct()
    {
        const string source = "namespace Example { public class D {} public class C { public static global::Example.D[] operator +(C left, global::Example.D[] right) => new D[1]; public static global::Example.D[] operator checked +(C left, global::Example.D[] right) => new D[2]; public static explicit operator global::Example.D[](C value) => new D[3]; public static explicit operator checked global::Example.D[](C value) => new D[4]; public static int Run() { var c = new C(); var d = new D[0]; return (c + d).Length * 1000 + checked(c + d).Length * 100 + ((D[])c).Length * 10 + checked((D[])c).Length; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), requireUse: true, runtimeResult: 1234);
    }

    [Test]
    public void ArrayAndNullableConversionRuntimeUsesPreservedValues()
    {
        const string source = "namespace Example { public class D { public int Value; } public class C { public static global::Example.D[] operator +(C left, global::Example.D[] right) => right; public static implicit operator global::Example.D?(C value) => new D { Value = 8 }; public static int Run() { var c = new C(); var d = new D[] { new D { Value = 7 } }; D? converted = c; return (c + d)[0].Value * 10 + converted.Value; } } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), requireUse: true, runtimeResult: 78);
    }

    [TestCase("global::Example.Missing[]", "CS0234", TypeKind.Error)]
    [TestCase("global::Example.Missing?", "CS0234", TypeKind.Error)]
    [TestCase("global::Example.R[]", "CS0611", TypeKind.Struct)]
    [TestCase("global::Example.R?", "CS0306", TypeKind.Struct)]
    public void MissingAndRefLikeConversionTargetsRetainActualErrors(string type, string diagnostic, TypeKind kind)
    {
        var source = "namespace Example { public ref struct R {} public class C { public static implicit operator " + type + "(C value) => default; } }";
        var tree = CSharpSyntaxTree.ParseText(source); var model = Compile(tree, NullableContextOptions.Disable).GetSemanticModel(tree);
        var leaf = tree.GetRoot().DescendantNodes().OfType<ConversionOperatorDeclarationSyntax>().Single().Type switch
        {
            ArrayTypeSyntax array => array.ElementType,
            NullableTypeSyntax nullable => nullable.ElementType,
            _ => throw new InvalidOperationException()
        };
        var actual = model.GetTypeInfo(leaf).Type!;
        Assert.That(actual.TypeKind, Is.EqualTo(kind));
        if (kind == TypeKind.Struct)
        {
            Assert.That(((INamedTypeSymbol)actual).IsRefLikeType, Is.True);
        }
        AssertRewrite(source, source, errorCode: diagnostic);
    }

    [Test]
    public void IllegalArrayReturnDoesNotBlockIndependentLegalNullableParameter()
    {
        const string source = "namespace Example { public ref struct R {} public class D {} public class C { public static global::Example.R[] operator +(C left, global::Example.D? right) => default; } }";
        AssertRewrite(source, source.Replace("global::Example.D", "D"), errorCode: "CS0611");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNonePreservesImportPermission(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class D {} public class C { public static implicit operator global::Example.D[](C value) => null; } }"
            : "using System; namespace Example { public class C { public static implicit operator global::System.DateTimeOffset?(C value) => default; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.D", "D") : source, documentationMode: DocumentationMode.None);
    }

    [Test]
    public void ScalarFieldActivationDoesNotAuthorizeNullableConversionImport()
    {
        const string source = "using System; namespace Example { public class C { public global::System.DateTimeOffset Seed; public static implicit operator global::System.DateTimeOffset?(C value) => default; } }";
        AssertRewrite(source, source.Replace("global::System.DateTimeOffset Seed", "DateTimeOffset Seed"), allowHiddenUnusedRemoval: true);
    }

    [Test]
    public void ExplicitInterfaceWrapperImplementationRetainsItsExactSlots()
    {
        const string source = "namespace Example { public class D {} public interface I<T> where T : I<T> { static abstract D[] operator +(T left, D[] right); } public class C : I<C> { static global::Example.D[] I<C>.operator +(C left, global::Example.D[] right) => right; } }";
        AssertRewrite(source, source);
    }

    [TestCase("public object Protected(object value) => (global::System.Exception[])(value);")]
    [TestCase("public object Array(object value) => (global::System.Exception[])value;")]
    [TestCase("public object Nullable(object value) => (global::System.DateTimeOffset?)value;")]
    public void HistoricalWrapperCastLiteralsRemainOutsideSignatureOnlyPermission(string member)
    {
        // The historical protected-array cast is a positive owed by the broader expression inventory.
        // This signature-only checkpoint must not claim that later obligation completed.
        var source = "using System; public class C { " + member + " }";
        AssertRewrite(source, source);
    }

    [Test]
    public void OperatorSignatureEditsPreserveActualCapturedLambdaArgumentText()
    {
        const string source = "using System; using System.Runtime.CompilerServices; namespace Example { public class D {} public class C { public static global::Example.D[] operator +(C left, global::Example.D[] right) => Capture(() => (global::Example.D[])null); private static D[] Capture(Func<D[]> value, [CallerArgumentExpression(\"value\")] string expression = null) => value(); public static D[] Use(C left, D[] right) => left + right; } }";
        var tree = CSharpSyntaxTree.ParseText(source); var model = Compile(tree, NullableContextOptions.Disable).GetSemanticModel(tree);
        var call = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single(n => n.Expression.ToString() == "Capture");
        var operation = (IInvocationOperation)model.GetOperation(call)!;
        Assert.That(operation.Arguments.Single(a => a.IsImplicit).Value.ConstantValue.Value, Is.EqualTo("() => (global::Example.D[])null"));
        var expected = source.Replace("global::Example.D[] operator", "D[] operator").Replace("global::Example.D[] right", "D[] right");
        AssertRewrite(source, expected, requireUse: true);
    }

    [Test]
    public void AnnotatedNullableLeafIsRetained()
    {
        const string source = "namespace Example { public class D {} public class C { public static implicit operator global::Example.D?(C value) => null; } }";
        var tree = CSharpSyntaxTree.ParseText(source); var leaf = tree.GetRoot().DescendantNodes().OfType<NullableTypeSyntax>().Single().ElementType;
        var annotation = new SyntaxAnnotation("opaque-constructed-operator-leaf");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(leaf, leaf.WithAdditionalAnnotations(annotation)), tree.Options);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), Compile(tree, NullableContextOptions.Disable).GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    private static CSharpCompilation Compile(SyntaxTree tree, NullableContextOptions context)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("OperatorConstructedFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context));
    }

    private static void AssertRewrite(string source, string expected, NullableContextOptions context = NullableContextOptions.Disable, bool requireUse = false,
        bool requireMetadata = false, int? runtimeResult = null, string? errorCode = null, DocumentationMode documentationMode = DocumentationMode.Diagnose, bool allowHiddenUnusedRemoval = false)
    {
        var tree = CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithDocumentationMode(documentationMode));
        var before = Compile(tree, context);
        var beforeModel = before.GetSemanticModel(tree);
        var declarations = tree.GetRoot().DescendantNodes().OfType<BaseMethodDeclarationSyntax>().Where(x => x is OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax).ToArray();
        foreach (var declaration in declarations)
        {
            var method = beforeModel.GetDeclaredSymbol(declaration)!;
            if (declaration is OperatorDeclarationSyntax { ExplicitInterfaceSpecifier: not null })
            {
                Assert.That(method.MethodKind, Is.EqualTo(MethodKind.ExplicitInterfaceImplementation));
                Assert.That(method.ExplicitInterfaceImplementations, Has.Length.EqualTo(1));
                var contract = method.ExplicitInterfaceImplementations.Single();
                Assert.That(contract.MethodKind, Is.EqualTo(MethodKind.UserDefinedOperator));
                Assert.That(SymbolEqualityComparer.IncludeNullability.Equals(method.ReturnType, contract.ReturnType), Is.True);
                Assert.That(method.Parameters.Length, Is.EqualTo(contract.Parameters.Length));
                for (var index = 0; index < method.Parameters.Length; index++)
                {
                    Assert.That(SymbolEqualityComparer.IncludeNullability.Equals(method.Parameters[index].Type, contract.Parameters[index].Type), Is.True);
                }
            }
            else
            {
                Assert.That(method.MethodKind, Is.AnyOf(MethodKind.UserDefinedOperator, MethodKind.Conversion));
            }
            var slots = declaration.ParameterList.Parameters.Select(p => (Syntax: p.Type!, Contract: beforeModel.GetDeclaredSymbol(p)!.Type)).Append((declaration is OperatorDeclarationSyntax op ? op.ReturnType : ((ConversionOperatorDeclarationSyntax)declaration).Type, method.ReturnType));
            foreach (var (syntax, contract) in slots)
            {
                if (syntax is NullableTypeSyntax)
                {
                    Assert.That(contract.NullableAnnotation, Is.EqualTo(NullableAnnotation.Annotated));
                }
                if (syntax is ArrayTypeSyntax)
                {
                    Assert.That(contract, Is.InstanceOf<IArrayTypeSymbol>());
                }
            }
        }
        static string Type(ITypeSymbol type) => type is IArrayTypeSymbol array
            ? $"array:{array.Rank}:{array.IsSZArray}:{array.NullableAnnotation}:{Type(array.ElementType)}"
            : $"{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{type.ContainingAssembly?.Identity}:{type.NullableAnnotation}:{type.TypeKind}";
        static string Method(IMethodSymbol method) => $"{method.ContainingType.ToDisplayString()}:{method.MethodKind}:{method.MetadataName}:{method.ReturnsByRef}:{method.ReturnsByRefReadonly}:{Type(method.ReturnType)}|{string.Join(",", method.Parameters.Select(p => $"{p.RefKind}:{p.ScopedKind}:{p.IsParams}:{p.IsOptional}:{Type(p.Type)}"))}";
        static string[] Contracts(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<BaseMethodDeclarationSyntax>().Where(x => x is OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax).Select(x => Method(model.GetDeclaredSymbol(x)!)).ToArray();
        }
        static string[] Uses(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            var result = new System.Collections.Generic.List<string>();
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<BinaryExpressionSyntax>())
            {
                Assert.That(model.GetOperation(node), Is.InstanceOf<IBinaryOperation>());
                var operation = (IBinaryOperation)model.GetOperation(node)!;
                if (operation.OperatorMethod is { } method)
                {
                    result.Add($"binary:{operation.IsChecked}:{operation.IsLifted}:{Method(method)}");
                }
            }
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<PrefixUnaryExpressionSyntax>())
            {
                Assert.That(model.GetOperation(node), Is.InstanceOf<IUnaryOperation>());
                var operation = (IUnaryOperation)model.GetOperation(node)!;
                if (operation.OperatorMethod is { } method)
                {
                    result.Add($"unary:{operation.IsChecked}:{operation.IsLifted}:{Method(method)}");
                }
            }
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<CastExpressionSyntax>())
            {
                Assert.That(model.GetOperation(node), Is.InstanceOf<IConversionOperation>());
                var operation = (IConversionOperation)model.GetOperation(node)!;
                if (operation.OperatorMethod is { } method)
                {
                    result.Add($"cast:{operation.IsChecked}:{Method(method)}");
                }
            }
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                Assert.That(model.GetOperation(node), Is.InstanceOf<IInvocationOperation>());
                var invocation = (IInvocationOperation)model.GetOperation(node)!;
                result.Add($"call:{Method(invocation.TargetMethod)}|{string.Join(",", invocation.Arguments.Select(a => $"{a.ArgumentKind}:{a.IsImplicit}:{a.Parameter?.Ordinal}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.OutConversion.IsIdentity}:{a.Value.ConstantValue.HasValue}:{a.Value.ConstantValue.Value}"))}");
            }
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<ArrayCreationExpressionSyntax>())
            {
                Assert.That(model.GetOperation(node), Is.InstanceOf<IArrayCreationOperation>());
                var creation = (IArrayCreationOperation)model.GetOperation(node)!;
                result.Add($"creation:{Type(creation.Type!)}|{string.Join(",", creation.DimensionSizes.Select(s => $"{Type(s.Type!)}:{s.ConstantValue.HasValue}:{s.ConstantValue.Value}"))}");
            }
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(v => v.Initializer is not null))
            {
                var conversion = model.GetConversion(node.Initializer!.Value);
                if (conversion.IsUserDefined)
                {
                    Assert.That(conversion.MethodSymbol, Is.Not.Null);
                    result.Add("initializer:" + Method(conversion.MethodSymbol!));
                }
            }
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<ArrowExpressionClauseSyntax>())
            {
                var conversion = model.GetConversion(node.Expression);
                if (conversion.IsUserDefined)
                {
                    Assert.That(conversion.MethodSymbol, Is.Not.Null);
                    result.Add("implicit:" + Method(conversion.MethodSymbol!));
                }
            }
            return result.ToArray();
        }
        if (requireUse)
        {
            Assert.That(Uses(before).Any(u => u.StartsWith("binary:") || u.StartsWith("unary:") || u.StartsWith("cast:") || u.StartsWith("implicit:") || u.StartsWith("initializer:")), Is.True, "Actual operator/conversion must be selected before rewriting.");
        }
        using var a = new MemoryStream();
        var aEmit = before.Emit(a);
        if (errorCode is not null)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == errorCode && d.Severity == DiagnosticSeverity.Error), Is.True, string.Join(Environment.NewLine, before.GetDiagnostics()));
        }
        if (allowHiddenUnusedRemoval)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed), Is.True);
        }
        Assert.That(aEmit.Success, Is.EqualTo(errorCode is null), string.Join(Environment.NewLine, aEmit.Diagnostics));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), beforeModel);
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), (CSharpParseOptions)tree.Options), context);
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        Assert.That(Uses(after), Is.EqualTo(Uses(before)));
        static bool HiddenUnused(Diagnostic d) => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed;
        string[] Diagnostics(System.Collections.Generic.IEnumerable<Diagnostic> diagnostics) => diagnostics.Where(d => !allowHiddenUnusedRemoval || !HiddenUnused(d))
            .Select(d => $"{d.Id}:{d.Severity}:{d.IsSuppressed}:{d.GetMessage()}").OrderBy(x => x).ToArray();
        Assert.That(after.GetDiagnostics().Count(HiddenUnused), Is.LessThanOrEqualTo(before.GetDiagnostics().Count(HiddenUnused)));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var b = new MemoryStream();
        var bEmit = after.Emit(b);
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Count(HiddenUnused), Is.LessThanOrEqualTo(aEmit.Diagnostics.Count(HiddenUnused)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
        if (requireMetadata)
        {
            string[] Metadata(byte[] bytes)
            {
                var assembly = Assembly.Load(bytes); var nullability = new NullabilityInfoContext();
                return declarations.Select(declaration =>
                {
                    var method = beforeModel.GetDeclaredSymbol(declaration)!;
                    var reflected = assembly.GetType(method.ContainingType.ToDisplayString())!.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly).Single(m => m.Name == method.MetadataName);
                    var slots = reflected.GetParameters().Prepend(reflected.ReturnParameter).ToArray();
                    var syntax = declaration.ParameterList.Parameters.Select(p => p.Type!).Prepend(declaration is OperatorDeclarationSyntax op ? op.ReturnType : ((ConversionOperatorDeclarationSyntax)declaration).Type).ToArray();
                    for (var index = 0; index < slots.Length; index++)
                    {
                        if (syntax[index] is NullableTypeSyntax)
                        {
                            Assert.That(nullability.Create(slots[index]).ReadState, Is.EqualTo(NullabilityState.Nullable));
                        }
                    }
                    return reflected.Name + "|" + string.Join(",", slots.Select(p => $"{p.ParameterType.FullName}:{nullability.Create(p).ReadState}:{nullability.Create(p).WriteState}"));
                }).ToArray();
            }
            Assert.That(Metadata(b.ToArray()), Is.EqualTo(Metadata(a.ToArray())));
        }
        if (runtimeResult is { } expectedRuntime)
        {
            static int Run(byte[] bytes) => (int)Assembly.Load(bytes).GetType("Example.C")!.GetMethod("Run")!.Invoke(null, null)!;
            Assert.That(Run(a.ToArray()), Is.EqualTo(expectedRuntime));
            Assert.That(Run(b.ToArray()), Is.EqualTo(expectedRuntime));
        }
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
    }
}
