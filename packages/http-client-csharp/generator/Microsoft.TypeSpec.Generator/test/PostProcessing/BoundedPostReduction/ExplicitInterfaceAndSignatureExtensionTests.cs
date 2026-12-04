// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class ExplicitInterfaceAndSignatureExtensionTests
{
    [TestCase(
        "namespace Example { public class D {} public interface I { D M(D value); } public class C : I { global::Example.D global::Example.I.M(global::Example.D value) => value; } }",
        "namespace Example { public class D {} public interface I { D M(D value); } public class C : I { D I.M(D value) => value; } }")]
    [TestCase(
        "namespace Example { public class D {} public interface I<T> { void Write(T value); } public class C : I<D> { void global::Example.I<global::Example.D>.Write(global::Example.D value) {} } }",
        "namespace Example { public class D {} public interface I<T> { void Write(T value); } public class C : I<D> { void I<D>.Write(D value) {} } }")]
    [TestCase(
        "namespace Example { public class D {} public interface I { D Value { get; } } public class C : I { global::Example.D global::Example.I.Value => null!; } }",
        "namespace Example { public class D {} public interface I { D Value { get; } } public class C : I { D I.Value => null!; } }")]
    [TestCase(
        "namespace Example { public delegate void H(); public interface I { event H? E; } public class C : I { event global::Example.H? global::Example.I.E { add {} remove {} } } }",
        "namespace Example { public delegate void H(); public interface I { event H? E; } public class C : I { event H? I.E { add {} remove {} } } }")]
    [TestCase(
        "namespace Example { public class D {} public class Key {} public interface I { D this[Key k] { get; } } public class C : I { global::Example.D global::Example.I.this[global::Example.Key k] => null!; } }",
        "namespace Example { public class D {} public class Key {} public interface I { D this[Key k] { get; } } public class C : I { D I.this[Key k] => null!; } }")]
    [TestCase(
        "namespace Example { public class D {} public interface I<T> where T : I<T> { static abstract D operator +(T l, D r); } public class C : I<C> { static global::Example.D global::Example.I<C>.operator +(C l, global::Example.D r) => r; } }",
        "namespace Example { public class D {} public interface I<T> where T : I<T> { static abstract D operator +(T l, D r); } public class C : I<C> { static D I<C>.operator +(C l, D r) => r; } }")]
    public void ReducesExplicitInterfaceSpecifiersAndMemberSignatures(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase(
        "namespace Example { public class D {} public class Key {} public class C { public global::Example.D this[global::Example.Key k] => null!; } }",
        "namespace Example { public class D {} public class Key {} public class C { public D this[Key k] => null!; } }")]
    [TestCase(
        "namespace Example { public class D {} public class Box<T> {} public class C { public C(global::Example.Box<global::Example.D> v) {} } }",
        "namespace Example { public class D {} public class Box<T> {} public class C { public C(Box<D> v) {} } }")]
    [TestCase(
        "namespace Example { public class D {} public interface I<T> {} public class C : global::Example.I<global::Example.D> {} }",
        "namespace Example { public class D {} public interface I<T> {} public class C : I<D> {} }")]
    [TestCase(
        "namespace Example { public class D {} public interface I<T> {} public class C<U> where U : global::Example.I<global::Example.D> {} }",
        "namespace Example { public class D {} public interface I<T> {} public class C<U> where U : I<D> {} }")]
    [TestCase(
        "namespace Example { public class D {} public class Box<T> {} public delegate global::Example.Box<int> Del(global::Example.Box<global::Example.D> v); }",
        "namespace Example { public class D {} public class Box<T> {} public delegate Box<int> Del(Box<D> v); }")]
    public void ReducesIndexersGenericConstructorsDelegatesAndInheritance(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase(
        "namespace Example { public class D {} public class Box<T> {} public class C { public global::Example.Box<global::Example.D>? F; public global::Example.Box<int>[] P { get; } = null!; public global::Example.D[][] J; public global::Example.D?[] NA; public global::Example.D[]? AN; } }",
        "namespace Example { public class D {} public class Box<T> {} public class C { public Box<D>? F; public Box<int>[] P { get; } = null!; public D[][] J; public D?[] NA; public D[]? AN; } }")]
    [TestCase(
        "namespace Example { public class D {} public class Box<T> {} public class C { public (global::Example.D A, global::Example.Box<global::Example.D> B) M((global::Example.D X, int Y) p) => (p.X, null!); } }",
        "namespace Example { public class D {} public class Box<T> {} public class C { public (D A, Box<D> B) M((D X, int Y) p) => (p.X, null!); } }")]
    [TestCase(
        "namespace Example { public class D {} public class Box<T> {} public class C { public global::Example.Box<global::Example.D>? F1, F2; public (global::Example.D[], (global::Example.Box<global::Example.D>?, int)) Nested() => default; public static explicit operator global::Example.Box<global::Example.D>(C c) => null!; } }",
        "namespace Example { public class D {} public class Box<T> {} public class C { public Box<D>? F1, F2; public (D[], (Box<D>?, int)) Nested() => default; public static explicit operator Box<D>(C c) => null!; } }")]
    [TestCase(
        "using System.Collections.Generic; namespace Example { public class D {} public class C : global::System.Collections.Generic.IEqualityComparer<global::Example.D> { bool global::System.Collections.Generic.IEqualityComparer<global::Example.D>.Equals(global::Example.D? x, global::Example.D? y) => true; int global::System.Collections.Generic.IEqualityComparer<global::Example.D>.GetHashCode(global::Example.D obj) => 0; } }",
        "using System.Collections.Generic; namespace Example { public class D {} public class C : IEqualityComparer<D> { bool IEqualityComparer<D>.Equals(D? x, D? y) => true; int IEqualityComparer<D>.GetHashCode(D obj) => 0; } }")]
    public void ReducesGenericWrappersJaggedArraysAndTupleTypes(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { public interface I { void M(); } public class C : I { private interface I {} void global::Example.I.M() {} } }")]
    [TestCase("namespace Example { public class D {} public interface I { void M(); } public class C { void global::Example.I.M() {} } }")]
    [TestCase("namespace Example { public ref struct R {} public class C { public global::Example.R[][] Bad; } }")]
    [TestCase("namespace Example { public ref struct R {} public class C { public global::Example.R?[] Bad; } }")]
    [TestCase("namespace Example { public struct S {} public class C { public global::Example.S?? Bad; } }")]
    [TestCase("namespace Example { public ref struct R {} public class C { public (global::Example.R, int) Bad() => default; } }")]
    [TestCase("namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<int>? Bad; } }")]
    [TestCase("namespace Example { public class Box<T> where T : class {} public class C { public global::Example.Box<int> this[int i] => null!; } }")]
    [TestCase("namespace Example { public class Box<T> where T : class {} public delegate global::Example.Box<int> BadDel(); }")]
    [TestCase("namespace Example { public class D {} public class C { public global::Example./* keep */D[][] Keep; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class D {} public class C { public Expression<System.Func<object>> M() => () => default((global::Example.D, int)); } }")]
    public void RetainsShadowedInvalidTriviaAndObservedSignatures(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, verifyCleanRecompile: false);
    }
}
