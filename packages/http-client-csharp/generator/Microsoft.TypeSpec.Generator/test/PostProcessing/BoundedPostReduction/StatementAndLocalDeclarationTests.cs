// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class StatementAndLocalDeclarationTests
{
    [TestCase(
        "namespace Example { public class Box<T> {} public class Inner {} public class C { public void M() { global::Example.Box<global::Example.Inner> b = new(); } } }",
        "namespace Example { public class Box<T> {} public class Inner {} public class C { public void M() { Box<Inner> b = new(); } } }")]
    [TestCase(
        "namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { public void M() { using global::Example.D d = new D(); } } }",
        "namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { public void M() { using D d = new D(); } } }")]
    [TestCase(
        "namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { public void M() { using (global::Example.D d = new D()) {} } } }",
        "namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { public void M() { using (D d = new D()) {} } } }")]
    [TestCase(
        "using System; namespace Example { public class C { public void M() { try {} catch (global::System.InvalidOperationException e) { _ = e; } } } }",
        "using System; namespace Example { public class C { public void M() { try {} catch (InvalidOperationException e) { _ = e; } } } }")]
    [TestCase(
        "using System.Collections.Generic; namespace Example { public class D {} public class C { public void M(List<D> items) { foreach (global::Example.D item in items) { _ = item; } } } }",
        "using System.Collections.Generic; namespace Example { public class D {} public class C { public void M(List<D> items) { foreach (D item in items) { _ = item; } } } }")]
    [TestCase(
        "using System.Collections.Generic; namespace Example { public class D {} public class C { public void M(Dictionary<string, D> map) { map.TryGetValue(\"k\", out global::Example.D? v); } } }",
        "using System.Collections.Generic; namespace Example { public class D {} public class C { public void M(Dictionary<string, D> map) { map.TryGetValue(\"k\", out D? v); } } }")]
    [TestCase(
        "namespace Example { public class D {} public class C { public D M(D input) { global::Example.D Helper(global::Example.D x) { global::Example.D local = x; return local; } return Helper(input); } } }",
        "namespace Example { public class D {} public class C { public D M(D input) { D Helper(D x) { D local = x; return local; } return Helper(input); } } }")]
    [TestCase(
        "namespace Example { public class D {} public class C { public System.Func<D, D> M() => (global::Example.D x) => { global::Example.D local = x; return local; }; } }",
        "namespace Example { public class D {} public class C { public System.Func<D, D> M() => (D x) => { D local = x; return local; }; } }")]
    [TestCase(
        "namespace Example { public class D {} public class C { public D P { get { global::Example.D d = new(); return d; } } public C() { global::Example.D d = new(); _ = d; } } }",
        "namespace Example { public class D {} public class C { public D P { get { D d = new(); return d; } } public C() { D d = new(); _ = d; } } }")]
    [TestCase(
        "using System.Threading.Tasks; namespace Example { public class D : System.IAsyncDisposable { public ValueTask DisposeAsync() => default; } public class C { public async Task M() { await using global::Example.D d1 = new(); await using (global::Example.D d2 = new()) {} } } }",
        "using System.Threading.Tasks; namespace Example { public class D : System.IAsyncDisposable { public ValueTask DisposeAsync() => default; } public class C { public async Task M() { await using D d1 = new(); await using (D d2 = new()) {} } } }")]
    [TestCase(
        "using System.Collections.Generic; using System.Threading.Tasks; namespace Example { public class D {} public class C { public async Task M(IAsyncEnumerable<D> items) { await foreach (global::Example.D item in items) { _ = item; } } } }",
        "using System.Collections.Generic; using System.Threading.Tasks; namespace Example { public class D {} public class C { public async Task M(IAsyncEnumerable<D> items) { await foreach (D item in items) { _ = item; } } } }")]
    [TestCase(
        "using System; namespace Example { public class MyEx<T> : Exception {} public class D {} public class C { public void M() { try {} catch (global::Example.MyEx<global::Example.D>) {} catch (global::System.InvalidOperationException) {} } } }",
        "using System; namespace Example { public class MyEx<T> : Exception {} public class D {} public class C { public void M() { try {} catch (MyEx<D>) {} catch (InvalidOperationException) {} } } }")]
    [TestCase(
        "using System.Collections.Generic; namespace Example { public class D {} public class C { public void M(Dictionary<string, D> map) { map.TryGetValue(\"k\", out global::Example.D? _); } } }",
        "using System.Collections.Generic; namespace Example { public class D {} public class C { public void M(Dictionary<string, D> map) { map.TryGetValue(\"k\", out D? _); } } }")]
    [TestCase(
        "namespace Example { public class Box<T> {} public class D {} public class C { public void M() { global::Example.Box<global::Example.D> Helper(global::Example.D? x) => new(); _ = Helper(null); } } }",
        "namespace Example { public class Box<T> {} public class D {} public class C { public void M() { Box<D> Helper(D? x) => new(); _ = Helper(null); } } }")]
    public void ReducesLocalsUsingCatchForEachOutLocalFunctionsAndLambdas(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { public class D {} public class C { class D {} public void M() { global::Example.D d = null!; _ = d; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public void M() { void Helper<D>(global::Example.D x) { _ = x; } Helper<int>(new()); } } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class D {} public class C { public string M() => Cap((global::Example.D x) => x); static string Cap(System.Func<D, D> f, [CallerArgumentExpression(\"f\")] string e = \"\") => e; } }")]
    [TestCase("namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { class D {} public void M() { using (global::Example.D d = new()) {} } } }")]
    [TestCase("namespace Example { public class MyEx : System.Exception {} public class C { class MyEx {} public void M() { try {} catch (global::Example.MyEx e) { _ = e; } } } }")]
    [TestCase("using System.Collections.Generic; namespace Example { public class D {} public class C { class D {} public void M(List<global::Example.D> items) { foreach (global::Example.D item in items) { _ = item; } } } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class D {} public class C { public Expression<System.Func<D, D>> M() => (global::Example.D x) => x; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class D {} public class C { public string M() => Cap(out global::Example.D d); static string Cap(out D x, [CallerArgumentExpression(\"x\")] string e = \"\") { x = null!; return e; } } }")]
    [TestCase("namespace Example { public class Box<T> where T : class {} public class C { public void M() { global::Example.Box<int> bad = default!; _ = bad; } } }")]
    [TestCase("namespace Example { public class D {} public class C { public void M() { global::Example./* keep */D d = null!; _ = d; } } }")]
    public void RetainsShadowedObservedInvalidAndTriviaProtectedDeclarations(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, nullableContext: NullableContextOptions.Enable, verifyCleanRecompile: false);
    }
}
