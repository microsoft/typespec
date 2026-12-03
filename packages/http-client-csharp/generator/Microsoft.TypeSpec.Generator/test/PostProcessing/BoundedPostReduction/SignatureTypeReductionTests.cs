// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class SignatureTypeReductionTests
{
    [Test]
    public void MethodsConstructorsDelegatesEventsAndOperatorsReduceSupportedTypes()
    {
        const string source = """
            namespace Example
            {
                public class D {}
                public struct S {}
                public class Box<T> {}
                public delegate global::Example.D? Callback(global::Example.D[] items, global::Example.S? count);
                public class C
                {
                    public C(global::Example.D dep, global::Example.D[] items, global::Example.S? count) {}
                    public global::Example.D Scalar(global::Example.D input) => input;
                    public global::Example.D[] ArrayMethod(global::Example.S? value) => null!;
                    public global::Example.Box<string?> GenericMethod(global::Example.Box<string?> value) => value;
                    public event global::Example.Callback? Changed;
                    public event global::Example.Callback ExplicitChanged { add {} remove {} }
                    public static global::Example.D? operator +(C left, global::Example.D[] right) => null;
                    public static implicit operator global::Example.D?(C value) => null;
                }
            }
            """;

        var expected = source
            .Replace("global::Example.D", "D")
            .Replace("global::Example.S", "S")
            .Replace("global::Example.Box", "Box")
            .Replace("global::Example.Callback", "Callback");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { public class D {} public interface I { D M(D value); } public class C : I { global::Example.D I.M(global::Example.D value) => value; } }")]
    [TestCase("namespace Example { public class D {} public interface I { D[] M(D[] value); } public class C : I { global::Example.D[] I.M(global::Example.D[] value) => value; } }")]
    [TestCase("namespace Example { public delegate void H(); public interface I { event H? E; } public class C : I { event global::Example.H? I.E { add {} remove {} } } }")]
    [TestCase("namespace Example { public class D {} public interface I<T> where T : I<T> { static abstract D operator +(T l, D r); } public class C : I<C> { static global::Example.D I<C>.operator +(C l, global::Example.D r) => r; } }")]
    public void ExplicitInterfaceSignaturesAreRetained(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, nullableContext: NullableContextOptions.Enable);
    }

    [Test]
    public void InvalidGenericConstraintSlotIsRetainedWithoutBlockingValidSiblingSlot()
    {
        const string source = "namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<string> M(global::Example.Box<int> invalid, global::Example.Box<string> valid) => valid; } }";
        const string expected = "namespace Example { public class Box<T> where T : class {} public class C { public Box<string> M(global::Example.Box<int> invalid, Box<string> valid) => valid; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, verifyCleanRecompile: false);
    }

    [Test]
    public void InvalidNonDelegateEventRetainsErrorAndSource()
    {
        const string source = "namespace Example { public class D {} public class C { public event global::Example.D Changed; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, verifyCleanRecompile: false);
    }
}
