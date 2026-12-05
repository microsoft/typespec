// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class DeclarationTypeReductionTests
{
    [Test]
    public void FieldAndPropertyDeclarationsReduceScalarArrayNullableAndGenericOuterNames()
    {
        const string source = """
            #nullable disable
            namespace Example
            {
                public class D {}
                public struct S {}
                public class Box<T> {}
                public class C
                {
                    public global::Example.D Field;
                    public global::Example.D[] ArrayField;
                    public global::Example.S? NullableValueField;
                    public global::Example.Box<string> GenericField;
                    public global::Example.D Prop { get; set; }
                    public global::Example.D[,] MatrixProp { get; set; }
                    public global::Example.Box<int> GenericProp { get; set; }
                }
            }
            """;

        var expected = source
            .Replace("global::Example.D", "D")
            .Replace("global::Example.S", "S")
            .Replace("global::Example.Box", "Box");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void NullableReferenceDeclarationPreservesNullabilityUnderNullableEnable()
    {
        const string source = "namespace Example { public class D {} public class C { public global::Example.D? Field; public global::Example.D? Prop { get; set; } } }";
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            "namespace Example { public class D {} public class C { public D? Field; public D? Prop { get; set; } } }",
            nullableContext: NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { public class D {} public interface I { D Value { get; } } public class C : I { global::Example.D I.Value => null; } }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example.D[][] Jagged; } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public global::Example.Box</* keep */int> Value; } }")]
    public void ExplicitInterfacePropertiesJaggedArraysAndGenericInnerTriviaAreRetained(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }

    [TestCase("namespace Example { public ref struct R {} public class C { public global::Example.R[] Bad; } }")]
    [TestCase("namespace Example { public ref struct R {} public class C { public global::Example.R? Bad; } }")]
    [TestCase("namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<int> Bad; } }")]
    [TestCase("namespace Example { public class Box<T> {} public static class S {} public class C { public global::Example.Box<S> Bad; } }")]
    public void InvalidRefLikeConstraintAndStaticTypeArgumentsRetainErrorAndSource(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, verifyCleanRecompile: false);
    }

    [Test]
    public void GenericProofRejectsMismatchedNullabilityContract()
    {
        const string source = "namespace Example { public class Box<T> {} public class C { public global::Example.Box<string?> Value; } }";
        var compilation = BoundedPostReductionTestHelpers.CreateCompilation(source, out var tree, NullableContextOptions.Enable);
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<FieldDeclarationSyntax>().Single();
        var field = (IFieldSymbol)model.GetDeclaredSymbol(declaration.Declaration.Variables.Single())!;
        var generics = new GenericTypeNameReduction(model, new ExistingNamespaceImportSafety(tree.GetRoot(), model));

        Assert.That(generics.TryShorten(declaration.Declaration.Type, [field.Type], field.ContainingNamespace), Is.Not.Null);

        var original = (INamedTypeSymbol)field.Type;
        var nestedDifferent = original.ConstructedFrom
            .Construct(original.TypeArguments[0].WithNullableAnnotation(NullableAnnotation.NotAnnotated))
            .WithNullableAnnotation(original.NullableAnnotation);
        Assert.That(generics.TryShorten(declaration.Declaration.Type, [nestedDifferent], field.ContainingNamespace), Is.Null);
    }
}
