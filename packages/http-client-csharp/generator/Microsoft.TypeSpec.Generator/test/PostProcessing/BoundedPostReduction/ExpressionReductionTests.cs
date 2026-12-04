// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class ExpressionReductionTests
{
    [Test]
    public void ObjectCreationReducesScalarAndConstructedGenericInHybridMode()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void StaticMemberReceiverReducesMethodGenericMethodPropertyFieldAndEnum()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class Clock { public static int Now() => 1; } public class C { public string M() => Cap(global::Example.Clock.Now()); private static string Cap(int v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("using System.Linq.Expressions; namespace Example { public class Clock { public static int Now() => 1; } public class C { public Expression<System.Func<int>> M() => () => global::Example.Clock.Now(); } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class Clock { public static int Now() => 1; } public class C { public string M() => Cap(nameof(global::Example.Clock.Now)); private static string Cap(string v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("using System.Runtime.CompilerServices; namespace Example { public class D {} public class C { public string M() => Cap(new global::Example.D()); private static string Cap(object v, [CallerArgumentExpression(\"v\")] string e = null) => e; } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() => new global::Example./* keep */D(); } }")]
    public void SourceObservedAndTriviaProtectedExpressionsAreRetained(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }

    [Test]
    public void ExtensionReceiverSourceObservationRetainsObservedCallsAndReducesNonObservingControl()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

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
