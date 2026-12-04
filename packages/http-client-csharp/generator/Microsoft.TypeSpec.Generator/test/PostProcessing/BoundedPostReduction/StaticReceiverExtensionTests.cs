// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class StaticReceiverExtensionTests
{
    [TestCase(
        "namespace Example { public class Box<T> { public static int Count => 1; public static Box<T> Create() => new(); } public class C { public int P() => global::Example.Box<int>.Count; public Box<int> M() => global::Example.Box<int>.Create(); } }",
        "namespace Example { public class Box<T> { public static int Count => 1; public static Box<T> Create() => new(); } public class C { public int P() => Box<int>.Count; public Box<int> M() => Box<int>.Create(); } }")]
    [TestCase(
        "namespace Example { public class Inner {} public class Box<T> { public static Box<T> Create() => new(); } public class C { public Box<Inner> M() => global::Example.Box<global::Example.Inner>.Create(); } }",
        "namespace Example { public class Inner {} public class Box<T> { public static Box<T> Create() => new(); } public class C { public Box<Inner> M() => Box<Inner>.Create(); } }")]
    [TestCase(
        "using System; namespace Example { public static class Helper { public static int Parse(string s) => 0; } public class C { public Func<string, int> F() => global::Example.Helper.Parse; public int Run(Func<string, int> fn) => fn(\"1\"); public int M() => Run(global::Example.Helper.Parse); } }",
        "using System; namespace Example { public static class Helper { public static int Parse(string s) => 0; } public class C { public Func<string, int> F() => Helper.Parse; public int Run(Func<string, int> fn) => fn(\"1\"); public int M() => Run(Helper.Parse); } }")]
    [TestCase(
        "using System.Runtime.CompilerServices; namespace Example { public enum Mode { Fast } public class C { public string M() => Cap(global::Example.Mode.Fast, 1); static string Cap(Mode unobserved, int observed, [CallerArgumentExpression(\"observed\")] string e = \"\") => e; } }",
        "using System.Runtime.CompilerServices; namespace Example { public enum Mode { Fast } public class C { public string M() => Cap(Mode.Fast, 1); static string Cap(Mode unobserved, int observed, [CallerArgumentExpression(\"observed\")] string e = \"\") => e; } }")]
    [TestCase(
        "using System.Collections.Generic; namespace Example { public class C { public object M() => global::System.Collections.Generic.Comparer<int>.Default; } }",
        "using System.Collections.Generic; namespace Example { public class C { public object M() => Comparer<int>.Default; } }")]
    [TestCase(
        "namespace Example { public static class StaticBox<T> { public static int M() => 1; } public class C { public int Run() => global::Example.StaticBox<int>.M(); } }",
        "namespace Example { public static class StaticBox<T> { public static int M() => 1; } public class C { public int Run() => StaticBox<int>.M(); } }")]
    [TestCase(
        "using System.Threading.Tasks; namespace Example { public class @await<T> { public static int M() => 1; } public class C { public async Task<int> Run() { await Task.CompletedTask; return global::Example.@await<int>.M(); } } }",
        "using System.Threading.Tasks; namespace Example { public class @await<T> { public static int M() => 1; } public class C { public async Task<int> Run() { await Task.CompletedTask; return @await<int>.M(); } } }")]
    [TestCase(
        "using System; namespace Example { public static class Helper { public static int Parse(string s) => 0; public static int Parse(int x) => x; } public class C { public Func<string, int> F() => global::Example.Helper.Parse; public int Run(Func<string, int> fn) => fn(\"1\"); public int Run(int x) => x; public int M() => Run(global::Example.Helper.Parse); } }",
        "using System; namespace Example { public static class Helper { public static int Parse(string s) => 0; public static int Parse(int x) => x; } public class C { public Func<string, int> F() => Helper.Parse; public int Run(Func<string, int> fn) => fn(\"1\"); public int Run(int x) => x; public int M() => Run(Helper.Parse); } }")]
    [TestCase(
        "using System.Runtime.CompilerServices; namespace Example { public enum Mode { Fast } public class C { public string M() => Cap(observed: 1, unobserved: global::Example.Mode.Fast); static string Cap(Mode unobserved, int observed, [CallerArgumentExpression(\"observed\")] string e = \"\") => e; } }",
        "using System.Runtime.CompilerServices; namespace Example { public enum Mode { Fast } public class C { public string M() => Cap(observed: 1, unobserved: Mode.Fast); static string Cap(Mode unobserved, int observed, [CallerArgumentExpression(\"observed\")] string e = \"\") => e; } }")]
    [TestCase(
        "namespace Example { public class Clock { public static int Now() => 1; } public class C { public string T() => nameof(global::Example.Clock); public string M() => nameof(global::Example.Clock.Now); } }",
        "namespace Example { public class Clock { public static int Now() => 1; } public class C { public string T() => nameof(Clock); public string M() => nameof(Clock.Now); } }")]
    public void ReducesGenericReceiversMethodGroupsAndUnobservedSiblingArguments(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase("namespace Example { public class Clock {} public class C { class Clock {} public string T() => nameof(global::Example.Clock); } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class Clock {} public class C { public string T() => Cap(nameof(global::Example.Clock)); static string Cap(string v, [CallerArgumentExpression(\"v\")] string e = \"\") => e; } }")]

    [TestCase("using System.Runtime.CompilerServices; namespace Example { public enum Mode { Fast } public class C { public string M() => Cap(global::Example.Mode.Fast, 1); static string Cap(Mode observed, int other, [CallerArgumentExpression(\"observed\")] string e = \"\") => e; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public enum Mode { Fast } public class C { public string M() => Cap(unobserved: 1, observed: global::Example.Mode.Fast); static string Cap(int unobserved, Mode observed, [CallerArgumentExpression(\"observed\")] string e = \"\") => e; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public enum Mode { Fast } public class C { public string M() => Cap(\"ok\", items: global::Example.Mode.Fast); static string Cap(string s, [CallerArgumentExpression(\"items\")] string e = \"\", params Mode[] items) => e; } }")]
    [TestCase("namespace Example { public class Box<T> { public static int Count => 1; } public class C { private class Box<T> {} public int M() => global::Example.Box<int>.Count; } }")]
    [TestCase("namespace Example { public class Box<T> where T : class { public static int Count => 1; } public class C { public int M() => global::Example.Box<int>.Count; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class Box<T> { public static int Count => 1; } public class C { public Expression<System.Func<int>> M() => () => global::Example.Box<int>.Count; } }")]
    [TestCase("namespace Example { public class Box<T> { public static int Count => 1; } public class C { public int M() => global::Example.Box</* keep */int>.Count; } }")]
    public void RetainsObservedShadowedInvalidAndTriviaProtectedReceivers(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, verifyCleanRecompile: false);
    }
}
