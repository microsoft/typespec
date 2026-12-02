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
public class GenericDeclarationTypeReductionTests
{
    // Exact current literals are required positives, not weakened unsupported placeholders.
    [TestCase("namespace Example { class D<T> {} class C { public global::Example.D<int> Value; } }", "global::Example.D", "D")]
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int> Value { get; set; } } }", "global::Example.D", "D")]
    [TestCase("using System; namespace Example { class C { public global::System.Tuple<Uri> Value; } }", "global::System.Tuple", "Tuple")]
    [TestCase("public class D<T> {} public class C { public global::D<int> Value; }", "global::D", "D")]
    [TestCase("using System; namespace Example { public class C { public Uri[] Witness; public global::System.Tuple<Uri> Unmigrated; public global::System.Uri Value; } }", "global::System.", "")]
    [TestCase("using System; namespace Example { public class C { public Uri[] Witness { get; set; } public global::System.Tuple<Uri> Unmigrated { get; set; } public global::System.Uri Value { get; set; } } }", "global::System.", "")]
    public void OriginalGenericDeclarationLiteralsBecomeRequiredPositives(string source, string qualified, string shortened)
    {
        AssertRewrite(source, source.Replace(qualified, shortened));
    }

    [Test]
    public void HistoricalSameNamespaceFieldPreservesArityAndArgument()
    {
        const string source = "namespace Example { public class Container {} public class Container<T> {} public class Consumer { private global::Example.Container<int> Value; } }";
        AssertRewrite(source, source.Replace("global::Example.Container", "Container"));
    }

    [Test]
    public void UsedImportOuterPropertiesKeepTheirOwnArgumentSpellingAndEscapedToken()
    {
        const string source = "using System.Collections.Generic; namespace Sample { public class Clock { public List<int> Witness; public global::System.Collections.Generic.List<global::System.DateTimeOffset> First => default; public global::System.Collections.Generic.List<System.DateTimeOffset> Second => default; public global::System.Collections.Generic.@List<int> Third => default; } }";
        AssertRewrite(source, source.Replace("global::System.Collections.Generic.", ""));
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void NullableArgumentsAndMultipleDeclaratorsPreserveAllContracts(NullableContextOptions context)
    {
        const string source = "namespace Example { public class Box<T, U> {} public class C { public global::Example.Box<string?, global::System.Tuple<string?[]>> First, Second; public global::Example.Box<string, global::System.Tuple<string[]>> Plain { get; set; } } }";
        AssertRewrite(source, source.Replace("global::Example.Box", "Box"), context);
    }

    [Test]
    public void ContainingTypeParameterArgumentPreservesItsOwner()
    {
        const string source = "namespace Example { public class Box<T> {} public class C<T> { public global::Example.Box<T> Value; } }";
        AssertRewrite(source, source.Replace("global::Example.Box", "Box"));
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void ValueGenericAndArgumentWhitespaceKeepTheirExactContexts(NullableContextOptions context)
    {
        const string source = "namespace Example { public struct Box<T, U> {} public class C { public global::Example.Box<string?,\n    global::System.Tuple<string?[]>> Field; public global::Example.Box<int, string> Property { get; set; } } }";
        AssertRewrite(source, source.Replace("global::Example.Box", "Box"), context);
    }

    [TestCase("empty")]
    [TestCase("wrong-type")]
    [TestCase("nested-annotation")]
    [TestCase("second-contract")]
    [TestCase("annotated-top")]
    public void GenericProofRejectsEveryMismatchingActualContract(string mismatch)
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<string?> Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source); var compilation = Compile(tree, NullableContextOptions.Enable); var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<FieldDeclarationSyntax>().Single();
        var field = (IFieldSymbol)model.GetDeclaredSymbol(declaration.Declaration.Variables.Single())!;
        var names = new GenericTypeNameReduction(tree.GetRoot(), model);
        Assert.That(names.TryShorten(declaration.Declaration.Type, [field.Type], field.ContainingNamespace), Is.Not.Null, "The valid actual contract must first be admitted.");
        var original = (INamedTypeSymbol)field.Type;
        var nestedDifferent = original.ConstructedFrom.Construct(original.TypeArguments[0].WithNullableAnnotation(NullableAnnotation.NotAnnotated))
            .WithNullableAnnotation(original.NullableAnnotation);
        Assert.That(SymbolEqualityComparer.Default.Equals(nestedDifferent, original), Is.True);
        Assert.That(SymbolEqualityComparer.IncludeNullability.Equals(nestedDifferent, original), Is.False);
        ITypeSymbol[] contracts = mismatch switch
        {
            "empty" => [],
            "wrong-type" => [compilation.GetSpecialType(SpecialType.System_String)],
            "nested-annotation" => [nestedDifferent],
            "second-contract" => [original, nestedDifferent],
            "annotated-top" => [original.WithNullableAnnotation(NullableAnnotation.Annotated)],
            _ => throw new InvalidOperationException()
        };
        Assert.That(names.TryShorten(declaration.Declaration.Type, contracts, field.ContainingNamespace), Is.Null);
    }

    [TestCase("namespace Example { public class Box<T> {} public class C { public class Box<T> {} public global::Example.Box<int> Value; } }")]
    [TestCase("using Box = System.String; namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> Value; } }")]
    [TestCase("namespace Example { public class Outer { public class Box<T> {} } public class C { public global::Example.Outer.Box<int> Value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<int>[] Value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<int>? Value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box</* keep */int> Value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example./* keep */Box<int> Value; } }")]
    [TestCase("using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> M() => null; } }")]
    public void UnsupportedOrUnsafeGenericDeclarationsRetainTheirSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void OpaqueArgumentAnnotationRetainsCompleteOriginalType()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> Value; } }";
        var tree = CSharpSyntaxTree.ParseText(source);
        var argument = tree.GetRoot().DescendantNodes().OfType<GenericNameSyntax>().Single().TypeArgumentList.Arguments.Single();
        var annotation = new SyntaxAnnotation("opaque-generic-argument");
        tree = tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(argument, argument.WithAdditionalAnnotations(annotation)), tree.Options);
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), Compile(tree, NullableContextOptions.Disable).GetSemanticModel(tree));
        Assert.That(result.ToFullString(), Is.EqualTo(source));
        Assert.That(result.GetAnnotatedNodes(annotation).Count(), Is.EqualTo(1));
    }

    [TestCase("using System; namespace Example { class C { public global::System.Tuple<Uri>[][] Value; } }")]
    [TestCase("namespace Example { class D<T> {} class C { public global::Example.D<int>[][] Value; } }")]
    [TestCase("public class D<T> {} public class C { public global::D<int>[][] Value; }")]
    [TestCase("namespace Example { public class D<T> {} public class C { public global::Example.D<int>[][] Value { get; set; } } }")]
    [TestCase("using System; namespace Example { public class C { public Uri[] Witness; public global::System.Tuple<Uri>[][] Unmigrated; public Uri Value; } }")]
    [TestCase("using System; namespace Example { public class C { public Uri[] Witness { get; set; } public global::System.Tuple<Uri>[][] Unmigrated { get; set; } public Uri Value { get; set; } } }")]
    public void ReplacementControlsRequireActualJaggedGenericDeclaration(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source); var compilation = Compile(tree, NullableContextOptions.Disable); var model = compilation.GetSemanticModel(tree);
        var syntax = tree.GetRoot().DescendantNodes().OfType<ArrayTypeSyntax>().Single(t => t.ToString().Contains("global::"));
        Assert.That(model.GetTypeInfo(syntax).Type, Is.InstanceOf<IArrayTypeSymbol>());
        var outer = (IArrayTypeSymbol)model.GetTypeInfo(syntax).Type!;
        Assert.That(outer.IsSZArray, Is.True);
        Assert.That(outer.ElementType, Is.InstanceOf<IArrayTypeSymbol>());
        var inner = (IArrayTypeSymbol)outer.ElementType;
        Assert.That(inner.IsSZArray, Is.True);
        Assert.That(inner.ElementType, Is.InstanceOf<INamedTypeSymbol>());
        Assert.That(((INamedTypeSymbol)inner.ElementType).Arity, Is.EqualTo(1));
        AssertRewrite(source, source);
    }

    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<Missing> Value; } }", "CS0246")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<global::System.Tuple<Missing>> Value; } }", "CS0246")]
    [TestCase("namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<int> Value; } }", "CS0452")]
    [TestCase("namespace Example { public class Box<T> {} public ref struct R {} public class C { public global::Example.Box<R> Value; } }", "CS0306")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box<void> Value; } }", "CS1547")]
    public void ActualIllegalArgumentGraphsRetainErrorAndSpelling(string source, string diagnostic)
    {
        var tree = CSharpSyntaxTree.ParseText(source); var compilation = Compile(tree, NullableContextOptions.Disable);
        var model = compilation.GetSemanticModel(tree); var generic = tree.GetRoot().DescendantNodes().OfType<GenericNameSyntax>().First();
        Assert.That(model.GetTypeInfo(generic.Parent!).Type, Is.InstanceOf<INamedTypeSymbol>());
        var actual = (INamedTypeSymbol)model.GetTypeInfo(generic.Parent!).Type!;
        Assert.That(actual.Arity, Is.EqualTo(1));
        if (diagnostic == "CS0246")
        {
            static bool HasError(ITypeSymbol t) => t.TypeKind == TypeKind.Error || t is INamedTypeSymbol n && n.TypeArguments.Any(HasError);
            Assert.That(actual.TypeArguments.Any(HasError), Is.True);
        }
        if (diagnostic == "CS0452")
        {
            Assert.That(actual.TypeParameters.Single().HasReferenceTypeConstraint, Is.True);
            Assert.That(actual.TypeArguments.Single().IsValueType, Is.True);
        }
        if (diagnostic == "CS0306")
        {
            Assert.That(((INamedTypeSymbol)actual.TypeArguments.Single()).IsRefLikeType, Is.True);
        }
        AssertRewrite(source, source, errorCode: diagnostic);
    }

    [Test]
    public void InvalidConstraintDoesNotBlockIndependentLegalGenericSibling()
    {
        const string source = "namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<int> Invalid; public global::Example.Box<string> Valid; } }";
        AssertRewrite(source, source.Replace("global::Example.Box<string>", "Box<string>"), errorCode: "CS0452");
    }

    [TestCase("using System; using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.List<global::System.DateTimeOffset> First => default; public global::System.Collections.Generic.List<System.DateTimeOffset> Second => default; } }")]
    [TestCase("using System.Collections.Generic; namespace Sample { public class Clock { public global::System.Collections.Generic.@List<int> Value; } }")]
    public void HistoricalUnusedGenericImportPositivesRemainExplicitLaterObligations(string source)
    {
        // These historical positives need generic import activation, not an artificial witness.
        // The current used-import-only profile must retain them without claiming completion.
        AssertRewrite(source, source);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DocumentationModeNoneDoesNotGrantGenericImportActivation(bool sameNamespace)
    {
        var source = sameNamespace
            ? "namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> Value; } }"
            : "using System.Collections.Generic; namespace Example { public class C { public global::System.Collections.Generic.List<int> Value; } }";
        AssertRewrite(source, sameNamespace ? source.Replace("global::Example.Box", "Box") : source, documentationMode: DocumentationMode.None);
    }

    [TestCase("using @global = Other; namespace Other.Example { public class Box<T> {} public class C { public @global::Example.Box<global::System.String> Value; } }")]
    // cspell:disable-next-line -- Preserve the intentional Unicode-escaped alias lexeme in this regression.
    [TestCase("using \\u0067lobal = Other; namespace Other.Example { public class Box<T> {} public class C { public \\u0067lobal::Example.Box<global::System.String> Value; } }")]
    public void GlobalAliasInArgumentsCannotAuthorizeAnEscapedOuterAlias(string source)
    {
        AssertRewrite(source, source);
    }

    [TestCase(NullableContextOptions.Disable)]
    [TestCase(NullableContextOptions.Warnings)]
    [TestCase(NullableContextOptions.Annotations)]
    [TestCase(NullableContextOptions.Enable)]
    public void EmittedNestedGenericNullabilityAndRuntimeValuesArePreserved(NullableContextOptions context)
    {
        const string source = "using System; using System.Collections.Generic; namespace Example { public class C { public List<int> Witness; public global::System.Collections.Generic.List<global::System.Tuple<string?[]>> Field = new global::System.Collections.Generic.List<global::System.Tuple<string?[]>>(); public global::System.Collections.Generic.List<global::System.Tuple<string?[]>> Property { get; set; } = new global::System.Collections.Generic.List<global::System.Tuple<string?[]>>(); public static int Run() { var c = new C(); c.Field.Add(Tuple.Create(new string?[] { null, \"text\" })); c.Property = c.Field; return c.Property[0].Item1[1].Length; } } }";
        var expected = source.Replace("public global::System.Collections.Generic.List", "public List");
        AssertRewrite(source, expected, context, inspectEmission: true);
    }

    [Test]
    public void GenericFieldActivationDoesNotInheritScalarFieldImportPermission()
    {
        const string source = "using System; namespace Example { public class C { public global::System.Uri Seed; public global::System.Tuple<string> Value; } }";
        AssertRewrite(source, source.Replace("global::System.Uri", "Uri"), allowHiddenUnusedRemoval: true);
    }

    [Test]
    public void GenericPropertySignaturePreservesCapturedInitializerText()
    {
        const string source = "using System; using System.Runtime.CompilerServices; namespace Example { public class Box<T> {} public class C { public global::Example.Box<int> Value { get; set; } = Capture(() => new global::Example.Box<int>()); private static Box<int> Capture(Func<Box<int>> value, [CallerArgumentExpression(\"value\")] string text = null) => value(); } }";
        var tree = CSharpSyntaxTree.ParseText(source); var model = Compile(tree, NullableContextOptions.Disable).GetSemanticModel(tree);
        var syntax = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => i.Expression.ToString() == "Capture");
        var operation = (IInvocationOperation)model.GetOperation(syntax)!;
        Assert.That(operation.Arguments.Single(a => a.IsImplicit).Value.ConstantValue.Value, Is.EqualTo("() => new global::Example.Box<int>()"));
        AssertRewrite(source, source.Replace("public global::Example.Box", "public Box"));
    }

    [Test]
    public void InvalidPropertyConstraintDoesNotBlockLegalField()
    {
        const string source = "namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<int> Invalid { get; set; } public global::Example.Box<string> Valid; } }";
        AssertRewrite(source, source.Replace("global::Example.Box<string>", "Box<string>"), errorCode: "CS0452");
    }

    private static CSharpCompilation Compile(SyntaxTree tree, NullableContextOptions context)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("GenericDeclarationFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: context));
    }

    private static void AssertRewrite(string source, string expected, NullableContextOptions context = NullableContextOptions.Disable,
        string? errorCode = null, DocumentationMode documentationMode = DocumentationMode.Diagnose, bool inspectEmission = false, bool allowHiddenUnusedRemoval = false)
    {
        var tree = CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithDocumentationMode(documentationMode)); var before = Compile(tree, context); var model = before.GetSemanticModel(tree);
        var genericSlots = tree.GetRoot().DescendantNodes().OfType<GenericNameSyntax>().Where(n => n.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax)
            .Where(n => n.Ancestors().Any(a => a is FieldDeclarationSyntax or PropertyDeclarationSyntax)).ToArray();
        static string Type(ITypeSymbol type) => type switch
        {
            IArrayTypeSymbol array => $"array:{array.Rank}:{array.IsSZArray}:{array.NullableAnnotation}:{Type(array.ElementType)}",
            INamedTypeSymbol named => $"{named.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}:{named.ContainingAssembly?.Identity}:{named.NullableAnnotation}<{string.Join(",", named.TypeArguments.Select(Type))}>",
            ITypeParameterSymbol parameter => $"parameter:{parameter.TypeParameterKind}:{parameter.Ordinal}:{parameter.ContainingSymbol.ToDisplayString()}:{parameter.NullableAnnotation}",
            _ => $"{type.TypeKind}:{type.ToDisplayString()}:{type.NullableAnnotation}"
        };
        static string[] Contracts(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().Select(n => n switch
            {
                VariableDeclaratorSyntax variable when variable.Parent?.Parent is FieldDeclarationSyntax => model.GetDeclaredSymbol(variable) as IFieldSymbol,
                _ => null
            }).Where(f => f is not null).Select(f => $"field:{f!.Name}:{Type(f.Type)}")
                .Concat(tree.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>().Select(p => model.GetDeclaredSymbol(p)!).Select(p => $"property:{p.Name}:{Type(p.Type)}")).ToArray();
        }
        foreach (var syntax in genericSlots)
        {
            if (syntax.Parent!.Parent is ObjectCreationExpressionSyntax creation && creation.Type == syntax.Parent)
            {
                Assert.That(model.GetOperation(creation), Is.InstanceOf<IObjectCreationOperation>());
                var operation = (IObjectCreationOperation)model.GetOperation(creation)!;
                Assert.That(operation.Constructor, Is.Not.Null);
                Assert.That(operation.Type, Is.InstanceOf<INamedTypeSymbol>());
                Assert.That(SymbolEqualityComparer.IncludeNullability.Equals(operation.Type, model.GetTypeInfo(creation).Type), Is.True);
                Assert.That(model.GetSymbolInfo(syntax.Parent).Symbol, Is.InstanceOf<INamedTypeSymbol>());
                var named = (INamedTypeSymbol)model.GetSymbolInfo(syntax.Parent).Symbol!;
                Assert.That(SymbolEqualityComparer.IncludeNullability.Equals(operation.Type!.WithNullableAnnotation(named.NullableAnnotation), named), Is.True);
            }
            else
            {
                Assert.That(model.GetTypeInfo(syntax.Parent).Type, Is.InstanceOf<INamedTypeSymbol>(), $"Actual generic slot query: {syntax} parent={syntax.Parent.Kind()}:{syntax.Parent}");
            }
        }
        using var a = new MemoryStream(); var aEmit = before.Emit(a);
        if (errorCode is not null)
        {
            Assert.That(before.GetDiagnostics().Any(d => d.Id == errorCode && d.Severity == DiagnosticSeverity.Error), Is.True, string.Join(Environment.NewLine, before.GetDiagnostics()));
        }
        Assert.That(aEmit.Success, Is.EqualTo(errorCode is null), string.Join(Environment.NewLine, aEmit.Diagnostics));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model);
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString(), (CSharpParseOptions)tree.Options), context);
        Assert.That(Contracts(after), Is.EqualTo(Contracts(before)));
        // Every occurrence owns its arguments: compare order and exact tokens/trivia independently of spelling.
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
        static string[] Calls(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Select(call =>
            {
                Assert.That(model.GetOperation(call), Is.InstanceOf<IInvocationOperation>());
                var operation = (IInvocationOperation)model.GetOperation(call)!;
                return operation.TargetMethod.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "|" + string.Join(",", operation.Arguments.Select(a => $"{a.Parameter?.Ordinal}:{a.ArgumentKind}:{a.IsImplicit}:{a.InConversion.IsIdentity}:{a.InConversion.IsReference}:{a.OutConversion.IsIdentity}:{a.Value.ConstantValue.HasValue}:{a.Value.ConstantValue.Value}"));
            }).ToArray();
        }
        Assert.That(Calls(after), Is.EqualTo(Calls(before)));
        using var b = new MemoryStream(); var bEmit = after.Emit(b);
        Assert.That(bEmit.Success, Is.EqualTo(aEmit.Success), string.Join(Environment.NewLine, bEmit.Diagnostics));
        Assert.That(bEmit.Diagnostics.Count(HiddenUnused), Is.LessThanOrEqualTo(aEmit.Diagnostics.Count(HiddenUnused)));
        Assert.That(Diagnostics(bEmit.Diagnostics), Is.EqualTo(Diagnostics(aEmit.Diagnostics)));
        if (inspectEmission)
        {
            static string Shape(System.Reflection.NullabilityInfo info) => $"{info.Type.FullName}:{info.ReadState}:{info.WriteState}[{string.Join(",", info.GenericTypeArguments.Select(Shape))}]({(info.ElementType is { } element ? Shape(element) : "")})";
            string[] Inspect(byte[] bytes)
            {
                var type = Assembly.Load(bytes).GetType("Example.C")!; var nullable = new NullabilityInfoContext();
                Assert.That(type.GetMethod("Run")!.Invoke(null, null), Is.EqualTo(4));
                var field = nullable.Create(type.GetField("Field")!); var property = nullable.Create(type.GetProperty("Property")!);
                foreach (var slot in new[] { field, property })
                {
                    Assert.That(slot.GenericTypeArguments.Single().GenericTypeArguments.Single().ElementType!.ReadState, Is.EqualTo(NullabilityState.Nullable));
                }
                return [Shape(field), Shape(property)];
            }
            Assert.That(Inspect(b.ToArray()), Is.EqualTo(Inspect(a.ToArray())));
        }
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
    }
}
