// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class TypeOfDefaultArrayReductionTests
{
    [TestCase("namespace Example { class D {} class C { System.Type M() => typeof(global::Example.D); } }", "namespace Example { class D {} class C { System.Type M() => typeof(D); } }")]
    [TestCase("namespace Example { class D<T> {} class C { System.Type M() => typeof(global::Example.D<int>); } }", "namespace Example { class D<T> {} class C { System.Type M() => typeof(D<int>); } }")]
    [TestCase("namespace Example { class D<T> {} class Inner {} class C { System.Type M() => typeof(global::Example.D<global::Example.Inner>); } }", "namespace Example { class D<T> {} class Inner {} class C { System.Type M() => typeof(D<Inner>); } }")]
    [TestCase("namespace Example { struct D {} class C { D M() => default(global::Example.D); } }", "namespace Example { struct D {} class C { D M() => default(D); } }")]
    [TestCase("namespace Example { struct D<T> {} class C { D<int> M() => default(global::Example.D<int>); } }", "namespace Example { struct D<T> {} class C { D<int> M() => default(D<int>); } }")]
    [TestCase("namespace Example { struct D<T> {} class Inner {} class C { D<Inner> M() => default(global::Example.D<global::Example.Inner>); } }", "namespace Example { struct D<T> {} class Inner {} class C { D<Inner> M() => default(D<Inner>); } }")]
    [TestCase("namespace Example { class D {} class C { object M() => new global::Example.D[1]; } }", "namespace Example { class D {} class C { object M() => new D[1]; } }")]
    [TestCase("namespace Example { class D {} class C { object M() => new global::Example.D[1, 2]; } }", "namespace Example { class D {} class C { object M() => new D[1, 2]; } }")]
    [TestCase("namespace Example { class D {} class C { object M() => new global::Example.D[1][]; } }", "namespace Example { class D {} class C { object M() => new D[1][]; } }")]
    [TestCase("namespace Example { class D<T> {} class Inner {} class C { object M() => new global::Example.D<global::Example.Inner>[1]; } }", "namespace Example { class D<T> {} class Inner {} class C { object M() => new D<Inner>[1]; } }")]
    [TestCase("namespace Example { struct D<T> {} class C { System.Type M() => typeof(global::Example.D<int>); } }", "namespace Example { struct D<T> {} class C { System.Type M() => typeof(D<int>); } }")]
    [TestCase("namespace Example { struct D<T> {} class C { object M() => new global::Example.D<int>[1]; } }", "namespace Example { struct D<T> {} class C { object M() => new D<int>[1]; } }")]
    [TestCase("namespace Example { class D<T> {} class C { D<int> M() => default(global::Example.D<int>); } }", "namespace Example { class D<T> {} class C { D<int> M() => default(D<int>); } }")]
    [TestCase("namespace Example { static class S {} class C { System.Type M() => typeof(global::Example.S); } }", "namespace Example { static class S {} class C { System.Type M() => typeof(S); } }")]
    [TestCase("namespace Example { class D {} class C { object M() => new global::Example.D[] { new global::Example.D() }; } }", "namespace Example { class D {} class C { object M() => new D[] { new D() }; } }")]
    [TestCase("using System; namespace Example { class C { System.Type M() => typeof(global::System.DateTimeOffset); DateTimeOffset D() => default(global::System.DateTimeOffset); object A() => new global::System.DateTimeOffset[1]; } }", "using System; namespace Example { class C { System.Type M() => typeof(DateTimeOffset); DateTimeOffset D() => default(DateTimeOffset); object A() => new DateTimeOffset[1]; } }")]
    public void ShortensQualifiedTypeOfDefaultAndArrayCreationTypes(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase("namespace Example { class D {} class C { System.Type M() => typeof(global::Example.D); D? F() => default(global::Example.D); object A() => new global::Example.D[1]; } }", "namespace Example { class D {} class C { System.Type M() => typeof(D); D? F() => default(D); object A() => new D[1]; } }")]
    [TestCase("namespace Example { class D<T> {} class C { System.Type M() => typeof(global::Example.D<int>); D<int>? F() => default(global::Example.D<int>); object A() => new global::Example.D<int>[1]; } }", "namespace Example { class D<T> {} class C { System.Type M() => typeof(D<int>); D<int>? F() => default(D<int>); object A() => new D<int>[1]; } }")]
    [TestCase("namespace Example { struct D<T> {} class C { System.Type M() => typeof(global::Example.D<int>); D<int> F() => default(global::Example.D<int>); object A() => new global::Example.D<int>[1]; } }", "namespace Example { struct D<T> {} class C { System.Type M() => typeof(D<int>); D<int> F() => default(D<int>); object A() => new D<int>[1]; } }")]
    public void ShortensUnderNullableEnabled(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: Microsoft.CodeAnalysis.NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { class D {} class C { class D {} System.Type M() => typeof(global::Example.D); } }")]
    [TestCase("namespace Example { struct D {} class C { struct D {} global::Example.D M() => default(global::Example.D); } }")]
    [TestCase("namespace Example { class D {} class C { class D {} object M() => new global::Example.D[1]; } }")]
    [TestCase("namespace Example { class D<T> {} class C { System.Type M() => typeof(global::Example.D<>); } }")]
    [TestCase("namespace Example { class Outer { public class Inner {} } class C { System.Type M() => typeof(global::Example.Outer.Inner); Outer.Inner F() => default(global::Example.Outer.Inner); object A() => new global::Example.Outer.Inner[1]; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { class D {} static class Ext { public static string Cap(this object v, [CallerArgumentExpression(\"v\")] string e = null) => e; } class C { string M() => typeof(global::Example.D).Cap(); } }")]
    [TestCase("namespace Example { class D {} class C { System.Type M() => typeof(global::Example./* keep */D); } }")]
    [TestCase("namespace Example { struct D {} class C { D M() => default(global::Example./* keep */D); } }")]
    [TestCase("namespace Example { class D {} class C { object M() => new global::Example./* keep */D[1]; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { class D {} class C { string M() => Cap(typeof(global::Example.D)); static string Cap(object v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { struct D {} class C { string M() => Cap(default(global::Example.D)); static string Cap(object v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { class D {} class C { string M() => Cap(new global::Example.D[1]); static string Cap(object v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { class D {} class C { Expression<System.Func<object>> M() => () => new global::Example.D[1]; } }")]
    [TestCase("using System; namespace Example { class D {} class AAttribute : Attribute { public AAttribute(Type t) {} } [A(typeof(global::Example.D))] class C {} }")]
    public void RetainsShadowedUnboundTriviaAndObservedExpressions(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }
}
