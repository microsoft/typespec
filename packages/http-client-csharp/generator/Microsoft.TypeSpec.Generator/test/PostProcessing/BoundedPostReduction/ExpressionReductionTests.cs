// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class ExpressionReductionTests
{
    [Test]
    public void ObjectCreationReducesScalarAndConstructedGenericInHybridMode()
    {
        const string source = """
            using System.Collections.Generic;
            namespace Example
            {
                public class D {}
                public class C
                {
                    public object M1() => new global::Example.D();
                    public object M2() => new global::System.Collections.Generic.List<int>();
                }
            }
            """;

        var expected = source
            .Replace("global::Example.D", "D")
            .Replace("global::System.Collections.Generic.List", "List");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, allowUnusedNormalImports: true);
    }

    [Test]
    public void StaticMemberReceiverReducesMethodGenericMethodPropertyFieldAndEnum()
    {
        const string source = """
            using System;
            using System.Text.Json;
            namespace Example
            {
                public enum Kind { Alpha }
                public class Clock { public static int Tick = 1; public static int Now() => Tick; }
                public class C
                {
                    public int M1() => global::Example.Clock.Now();
                    public int M2() => global::Example.Clock.Tick;
                    public Kind M3() => global::Example.Kind.Alpha;
                    public T[] M4<T>() => global::System.Array.Empty<T>();
                    public JsonDocument M5(string s) => global::System.Text.Json.JsonDocument.Parse(s);
                }
            }
            """;

        var expected = source
            .Replace("global::Example.Clock", "Clock")
            .Replace("global::Example.Kind", "Kind")
            .Replace("global::System.Array", "Array")
            .Replace("global::System.Text.Json.JsonDocument", "JsonDocument");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, allowUnusedNormalImports: true);
    }

    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class Clock { public static int Now() => 1; } public class C { public string M() => Cap(global::Example.Clock.Now()); private static string Cap(int v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class Clock { public static int Now() => 1; } public class C { public Expression<System.Func<int>> M() => () => global::Example.Clock.Now(); } }")]
    [TestCase("namespace Example { public class Clock { public static int Now() => 1; } public class C { public string M() => nameof(global::Example.Clock.Now); } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class D {} public class C { public string M() => Cap(new global::Example.D()); private static string Cap(object v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() => new global::Example./* keep */D(); } }")]
    public void SourceObservedAndTriviaProtectedExpressionsAreRetained(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source, allowUnusedNormalImports: true);
    }
}
