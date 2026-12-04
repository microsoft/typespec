// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class EnclosingStaticQualifierReductionTests
{
    [TestCase(
        "namespace Example { public class C { public static void Validate(string id) {} public static string Tag => \"a\"; public void M(string id) { C.Validate(id); _ = C.Tag; } } }",
        "namespace Example { public class C { public static void Validate(string id) {} public static string Tag => \"a\"; public void M(string id) { Validate(id); _ = Tag; } } }")]
    [TestCase(
        "namespace Example { public class C { public static void Validate(string id) {} public void M(string id) { global::Example.C.Validate(id); } } }",
        "namespace Example { public class C { public static void Validate(string id) {} public void M(string id) { Validate(id); } } }")]
    [TestCase(
        "namespace Example { public class Base { public static void Validate(string id) {} } public class Derived : Base { public void M(string id) { Base.Validate(id); global::Example.Base.Validate(id); } } }",
        "namespace Example { public class Base { public static void Validate(string id) {} } public class Derived : Base { public void M(string id) { Validate(id); Validate(id); } } }")]
    [TestCase(
        "namespace Example { public class D {} public class C { public static T Echo<T>(T v) => v; public D M(D v) => C.Echo<global::Example.D>(v); } }",
        "namespace Example { public class D {} public class C { public static T Echo<T>(T v) => v; public D M(D v) => Echo<D>(v); } }")]
    [TestCase(
        "using System; namespace Example { public class C { public static int Parse(string s) => 0; public Func<string, int> F() => C.Parse; } }",
        "using System; namespace Example { public class C { public static int Parse(string s) => 0; public Func<string, int> F() => Parse; } }")]
    [TestCase(
        "namespace Example { public class Outer { public static int X => 1; public class Inner { public int M() => Outer.X; } } }",
        "namespace Example { public class Outer { public static int X => 1; public class Inner { public int M() => X; } } }")]
    [TestCase(
        "using System; namespace Example { public class C { public static Func<int, string> nameof = x => \"called\"; public string M(int x) => C.nameof(x); } }",
        "using System; namespace Example { public class C { public static Func<int, string> nameof = x => \"called\"; public string M(int x) => nameof(x); } }")]
    public void ReducesEnclosingAndBaseStaticQualifiers(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase("namespace Example { public class C { public static int Tag => 1; public int M(int Tag) => C.Tag + Tag; } }")]
    [TestCase("namespace Example { public class C { public static int Tag => 1; public int M(bool b) { int a = C.Tag; if (b) { int Tag = 2; a += Tag; } return a; } } }")]
    [TestCase("namespace Example { public class C { public static int Tag => 1; public int M(bool b) { System.Func<int> f = () => C.Tag; if (b) { int Tag = 2; return Tag; } return f(); } } }")]
    [TestCase("namespace Example { public class Base { public static int Parse(string s) => 0; } public class Derived : Base { public static int Parse(int x) => 1; public void M() { var f = Base.Parse; _ = f; } } }")]
    [TestCase("using System; namespace Example { public class Base { public static void Handle(object o) {} } public class Derived : Base { public static void Handle(string s) {} public Action<string> F() => Base.Handle; } }")]
    [TestCase("namespace Example { public class Base { public static int Tag => 1; } public class Derived : Base { public new static int Tag => 2; public int M() => Base.Tag; } }")]
    [TestCase("namespace Example { public static class Other { public static int Tag => 1; } public class C { public int M() => Other.Tag; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class C { public static int Tag => 1; public string M() => Cap(C.Tag); static string Cap(int v, [CallerArgumentExpression(\"v\")] string e = \"\") => e; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class C { public static int Tag => 1; public Expression<System.Func<int>> M() => () => C.Tag; } }")]
    [TestCase("namespace Example { public class C { public static int Tag => 1; public int M() => C./* keep */Tag; } }")]
    public void RetainsShadowedHiddenUnrelatedObservedAndTriviaProtectedStaticQualifiers(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }
}
