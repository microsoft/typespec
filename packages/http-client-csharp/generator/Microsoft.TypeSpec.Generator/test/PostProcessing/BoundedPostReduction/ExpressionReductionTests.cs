// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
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

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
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

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class Clock { public static int Now() => 1; } public class C { public string M() => Cap(global::Example.Clock.Now()); private static string Cap(int v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class Clock { public static int Now() => 1; } public class C { public Expression<System.Func<int>> M() => () => global::Example.Clock.Now(); } }")]
    [TestCase("namespace Example { public class Clock { public static int Now() => 1; } public class C { public string M() => nameof(global::Example.Clock.Now); } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class D {} public class C { public string M() => Cap(new global::Example.D()); private static string Cap(object v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() => new global::Example./* keep */D(); } }")]
    public void SourceObservedAndTriviaProtectedExpressionsAreRetained(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }

    [Test]
    public void ExtensionReceiverSourceObservationRetainsObservedCallsAndReducesNonObservingControl()
    {
        const string source = """
            using System.Runtime.CompilerServices;
            namespace Example
            {
                public class Clock
                {
                    public static string Text() => "ok";
                    public static string? MaybeText() => "ok";
                }
                public static class Ext
                {
                    public static string Observe(this string receiver, [CallerArgumentExpression("receiver")] string expr = null!) => expr;
                    public static string Pass(this string receiver) => receiver;
                }
                public class C
                {
                    public string DirectObserved() => global::Example.Clock.Text().Observe();
                    public string? ConditionalObserved() => global::Example.Clock.MaybeText()?.Observe();
                    public string NonObserving() => global::Example.Clock.Text().Pass();
                }
            }
            """;

        var expected = source.Replace(
            "public string NonObserving() => global::Example.Clock.Text().Pass();",
            "public string NonObserving() => Clock.Text().Pass();");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);

        // Emit and invoke the rewritten code to verify runtime CallerArgumentExpression capture matches original spelling.
        var reduced = BoundedPostReductionTestHelpers.Reduce(source, nullableContext: NullableContextOptions.Enable);
        var compilation = BoundedPostReductionTestHelpers.CreateCompilation(reduced, out _, NullableContextOptions.Enable);
        using var peStream = new MemoryStream();
        var emitResult = compilation.Emit(peStream);
        Assert.That(emitResult.Success, Is.True);
        peStream.Position = 0;

        var alc = new AssemblyLoadContext("ExtReceiverCaptureCheck", isCollectible: true);
        try
        {
            var assembly = alc.LoadFromStream(peStream);
            var hostType = assembly.GetType("Example.C")!;
            var instance = System.Activator.CreateInstance(hostType)!;
            Assert.That(hostType.GetMethod("DirectObserved")!.Invoke(instance, null), Is.EqualTo("global::Example.Clock.Text()"));
            Assert.That(hostType.GetMethod("ConditionalObserved")!.Invoke(instance, null), Is.EqualTo("global::Example.Clock.MaybeText()"));
            Assert.That(hostType.GetMethod("NonObserving")!.Invoke(instance, null), Is.EqualTo("ok"));
        }
        finally
        {
            alc.Unload();
        }
    }
}
