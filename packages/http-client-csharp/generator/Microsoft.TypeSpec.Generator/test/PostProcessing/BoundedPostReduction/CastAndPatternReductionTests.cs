// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.IO;
using System.Linq;
using System.Runtime.Loader;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class CastAndPatternReductionTests
{
    [TestCase("namespace Example { class D {} class C { object M(object value) => (global::Example.D)value; } }", "namespace Example { class D {} class C { object M(object value) => (D)value; } }")]
    [TestCase("namespace Example { class D {} class C { object M(object value) => value as global::Example.D; } }", "namespace Example { class D {} class C { object M(object value) => value as D; } }")]
    [TestCase("namespace Example { class D {} class C { bool M(object value) => value is global::Example.D; } }", "namespace Example { class D {} class C { bool M(object value) => value is D; } }")]
    [TestCase("namespace Example { class D<T> {} class C { object M(object value) => (global::Example.D<int>)value; } }", "namespace Example { class D<T> {} class C { object M(object value) => (D<int>)value; } }")]
    [TestCase("namespace Example { class D<T> {} class C { object M(object value) => value as global::Example.D<int>; } }", "namespace Example { class D<T> {} class C { object M(object value) => value as D<int>; } }")]
    [TestCase("namespace Example { class D<T> {} class C { bool M(object value) => value is global::Example.D<int>; } }", "namespace Example { class D<T> {} class C { bool M(object value) => value is D<int>; } }")]
    public void ShortensQualifiedCastAndPatternTypes(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void ShortensDeclarationPattern()
    {
        const string source = "namespace Example { class D {} class C { bool M(object value) => value is global::Example.D result && result != null; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [TestCase("namespace Example { class D {} class C { bool M(object value) => value switch { global::Example.D d => d != null, _ => false }; } }")]
    [TestCase("namespace Example { class D<T> {} class C { bool M(object value) => value switch { global::Example.D<int> => true, _ => false }; } }")]
    [TestCase("namespace Example { class D<T> {} class C { bool M(object value) => value is global::Example.D<int> d && d != null; } }")]
    [TestCase("namespace Example { class D {} class C { bool M(object value) { if (value is global::Example.D d) { return d != null; } else { return false; } } } }")]
    [TestCase("namespace Example { class D {} class C { private readonly object _x = (global::Example.D)null; object M(object value) { var y = value as global::Example.D; return y ?? _x; } } }")]
    [TestCase("using System; namespace Example { class C { object M(object value) => (global::System.DateTimeOffset)value; } }")]
    [TestCase("namespace Example { class A {} class B : A {} class C { object M(object value) => (global::Example.A)(global::Example.B)value; } }")]
    [TestCase("namespace Example { struct D { public static explicit operator D(int value) => default; } class C { D M(int value) => checked((global::Example.D)value); } }")]
    public void ReducesSwitchPatternAndCheckedUserConversion(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            source.Replace("global::Example.D", "D")
                  .Replace("global::Example.A", "A")
                  .Replace("global::Example.B", "B")
                  .Replace("global::System.DateTimeOffset", "DateTimeOffset"));
    }

    [TestCase("namespace Example { class D {} class C { class D {} object M(object value) => (global::Example.D)value; } }")]
    [TestCase("namespace Example { class D {} class C { class D {} object M(object value) => value as global::Example.D; } }")]
    [TestCase("namespace Example { class D {} class C { class D {} bool M(object value) => value is global::Example.D; } }")]
    [TestCase("namespace Example { class D {} class C { const D D = null; bool M(object value) => value switch { global::Example.D => true, _ => false }; } }")]
    [TestCase("namespace Example { class D {} class C { bool M(object value) { switch (value) { case global::Example.D d: return d != null; default: return false; } } } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { class D {} class C { Expression<System.Func<object, object>> M() => value => (global::Example.D)value; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { class D {} class C { Expression<System.Func<object, object>> M() => value => value as global::Example.D; } }")]
    [TestCase("namespace Example { class D {} class C { object M(object value) => (global::Example./* preserve */D)value; } }")]
    public void RetainsShadowedAndObservedTypes(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }

    [Test]
    public void CastGrammarAmbiguityRetainsQualification()
    {
        // The qualified spelling is parsed as a parenthesized expression, not a cast.
        const string source = "namespace Example { struct D { public static explicit operator D(int x) => default; } class C { object M(int value) { int D = 1; return (global::Example.D)+value; } } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, verifyCleanRecompile: false);
    }

    [Test]
    public void CastWithParenthesizedOperandAndLocalNameStillBindsAsCast()
    {
        const string source = "namespace Example { struct D { public static explicit operator D(int x) => default; } class C { object M(int value) { int D = 1; return (global::Example.D)(-value); } } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, source.Replace("global::Example.D", "D"));
    }

    [Test]
    public void NestedGenericArgumentReductionComposesOuterAndInnerGenericCast()
    {
        const string source = "namespace Example { class D<T> {} class Inner {} class C { object M(object value) => (global::Example.D<global::Example.Inner>)value; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(
            source,
            source.Replace("global::Example.D", "D").Replace("global::Example.Inner", "Inner"));
    }

    [Test]
    public void UserDefinedConversionPreservesRuntimeBehaviorAndDiagnostics()
    {
        const string source = "namespace Example { public struct D { public int Value; public static explicit operator D(int value) => new D { Value = value + 1 }; } public class C { public static int M(int value) => ((global::Example.D)value).Value; } }";
        var reduced = BoundedPostReductionTestHelpers.Reduce(source);
        Assert.That(reduced, Does.Contain("(D)value"));
        var originalCompilation = BoundedPostReductionTestHelpers.CreateCompilation(source, out _);
        var reducedCompilation = BoundedPostReductionTestHelpers.CreateCompilation(reduced, out _);
        Assert.That(reducedCompilation.GetDiagnostics().Select(d => (d.Id, d.Severity, d.GetMessage())),
            Is.EqualTo(originalCompilation.GetDiagnostics().Select(d => (d.Id, d.Severity, d.GetMessage()))));
        using var stream = new MemoryStream();
        Assert.That(reducedCompilation.Emit(stream).Success, Is.True);
        stream.Position = 0;
        var loadContext = new AssemblyLoadContext("CastConversionTest", isCollectible: true);
        try
        {
            var method = loadContext.LoadFromStream(stream).GetType("Example.C")!.GetMethod("M")!;
            Assert.That(method.Invoke(null, [41]), Is.EqualTo(42));
        }
        finally
        {
            loadContext.Unload();
        }
    }

    [Test]
    public void CallerArgumentExpressionRetainsObservedCastAndPattern()
    {
        const string source = "using System.Runtime.CompilerServices; namespace Example { class D {} class C { string M(object value) => Capture((global::Example.D)value, value is global::Example.D); static string Capture(object x, bool y, [CallerArgumentExpression(\"x\")] string text = null) => text; } }";
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }
}
