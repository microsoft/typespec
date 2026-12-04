// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class ThisQualificationReductionTests
{
    [TestCase(
        "namespace Example { public class C { private int _x; public int P { get; } public int M() => this._x + this.P + this.Helper(); private int Helper() => 1; } }",
        "namespace Example { public class C { private int _x; public int P { get; } public int M() => _x + P + Helper(); private int Helper() => 1; } }")]
    [TestCase(
        "namespace Example { public class Base { public string Id { get; } } public class C : Base { public string M() => this.Id; } }",
        "namespace Example { public class Base { public string Id { get; } } public class C : Base { public string M() => Id; } }")]
    [TestCase(
        "namespace Example { public class D {} public class C { public T Echo<T>(T v) => v; public D M(D v) => this.Echo<global::Example.D>(v); } }",
        "namespace Example { public class D {} public class C { public T Echo<T>(T v) => v; public D M(D v) => Echo<D>(v); } }")]
    [TestCase(
        "using System; namespace Example { public class C { public int Compute() => 1; public Func<int> F() => this.Compute; } }",
        "using System; namespace Example { public class C { public int Compute() => 1; public Func<int> F() => Compute; } }")]
    [TestCase(
        "namespace Example { public class C { private int value; private int @class; public int M() => this.value + this.@class; } }",
        "namespace Example { public class C { private int value; private int @class; public int M() => value + @class; } }")]
    [TestCase(
        "namespace Example { public class C { public T Echo<T>(T v) => v; public int M(int v) => this.Echo /* keep */ <int>(v); } }",
        "namespace Example { public class C { public T Echo<T>(T v) => v; public int M(int v) => Echo /* keep */ <int>(v); } }")]
    [TestCase(
        "using System; namespace Example { public class C { public event Action E; public Action Callback; public int Prop { get; set; } public void M() { this.E += () => {}; this.Callback(); var o = new C { Prop = this.Prop }; } } }",
        "using System; namespace Example { public class C { public event Action E; public Action Callback; public int Prop { get; set; } public void M() { E += () => {}; Callback(); var o = new C { Prop = Prop }; } } }")]
    [TestCase(
        "namespace Example { public class C { private int @await; public async System.Threading.Tasks.Task<int> M() => this.@await; } }",
        "namespace Example { public class C { private int @await; public async System.Threading.Tasks.Task<int> M() => @await; } }")]
    public void ReducesUnshadowedThisQualification(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase("namespace Example { public class C { private int await; public async System.Threading.Tasks.Task<int> M() => this.await; } }")]
    public void RetainsInvalidAwaitIdentifierInAsyncMethod(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, verifyCleanRecompile: false);
    }

    [TestCase("namespace Example { public class C { private int x; public C(int x) { this.x = x; } } }")]
    [TestCase("namespace Example { public class C { private int x; public int M() { int x = 1; return this.x + x; } } }")]
    [TestCase("namespace Example { public class C { private int x; public int M(bool b) { int a = this.x; if (b) { int x = 1; a += x; } return a; } } }")]
    [TestCase("namespace Example { public class C { private int x; public int M(bool b) { if (b) { int x = 1; _ = x; } return this.x; } } }")]
    [TestCase("namespace Example { public class C { private int x; public int M() { int a = this.x; System.Func<int, int> f = x => x + 1; return a + f(1); } } }")]
    [TestCase("namespace Example { public class C { private int Helper() => 1; public int M(bool b) { int a = this.Helper(); if (b) { int Helper = 2; a += Helper; } return a; } } }")]
    [TestCase("namespace Example { public class Color { public static int Calc() => 1; public static int M(int x) => 1; public int M(object x) => 2; public static int Value => 1; } public static class ColorExt { public static int Calc(this Color c) => 2; public static int Value(this Color c) => 2; } public class C { public Color Color { get; } public int A() => this.Color.Calc(); public int B() => this.Color.M(1); public int D() => this.Color.Value(); } }")]
    [TestCase("namespace Example { public static class Ext { public static int Inc(this C c) => 1; } public class C { public int M() => this.Inc(); } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class C { private int _x; public string M() => Cap(this._x); static string Cap(int v, [CallerArgumentExpression(\"v\")] string e = \"\") => e; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class C { private int _x; public Expression<System.Func<int>> M() => () => this._x; } }")]
    [TestCase("namespace Example { public class C { private int _x; public int M() => this./* keep */_x; } }")]
    public void RetainsShadowedExtensionObservedAndTriviaProtectedThisQualification(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }
}
