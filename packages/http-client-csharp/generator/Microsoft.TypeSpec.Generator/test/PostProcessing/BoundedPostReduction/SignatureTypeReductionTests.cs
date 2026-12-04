// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class SignatureTypeReductionTests
{
    [Test]
    public void MethodsConstructorsDelegatesEventsAndOperatorsReduceSupportedTypes()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { public class D {} public interface I { D M(D value); } public class C : I { global::Example.D I.M(global::Example.D value) => value; } }", "namespace Example { public class D {} public interface I { D M(D value); } public class C : I { D I.M(D value) => value; } }")]
    [TestCase("namespace Example { public class D {} public interface I { D[] M(D[] value); } public class C : I { global::Example.D[] I.M(global::Example.D[] value) => value; } }", "namespace Example { public class D {} public interface I { D[] M(D[] value); } public class C : I { D[] I.M(D[] value) => value; } }")]
    [TestCase("namespace Example { public delegate void H(); public interface I { event H? E; } public class C : I { event global::Example.H? I.E { add {} remove {} } } }", "namespace Example { public delegate void H(); public interface I { event H? E; } public class C : I { event H? I.E { add {} remove {} } } }")]
    [TestCase("namespace Example { public class D {} public interface I<T> where T : I<T> { static abstract D operator +(T l, D r); } public class C : I<C> { static global::Example.D I<C>.operator +(C l, global::Example.D r) => r; } }", "namespace Example { public class D {} public interface I<T> where T : I<T> { static abstract D operator +(T l, D r); } public class C : I<C> { static D I<C>.operator +(C l, D r) => r; } }")]
    public void ExplicitInterfaceSignaturesAreReduced(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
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
