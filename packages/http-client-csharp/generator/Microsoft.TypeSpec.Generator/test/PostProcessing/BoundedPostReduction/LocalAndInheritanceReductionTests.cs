// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class LocalAndInheritanceReductionTests
{
    [Test]
    public void OrdinaryMethodLocalsReduceScalarArrayAndNullableTypes()
    {
        const string source = """
            namespace Example
            {
                public class D {}
                public struct S {}
                public class C
                {
                    public object? M()
                    {
                        global::Example.D a = new D();
                        global::Example.D[] b = new D[0];
                        global::Example.D? c = null;
                        global::Example.S? d = null;
                        return (object?)a ?? (object?)b ?? (object?)c ?? d;
                    }
                }
            }
            """;

        var expected = source
            .Replace("global::Example.D", "D")
            .Replace("global::Example.S", "S");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { public void M() { using global::Example.D d = new D(); } } }")]
    [TestCase("namespace Example { public class D {} public class C { public System.Func<object> M() => () => { global::Example.D d = null; return d; }; } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() { object Local() { global::Example.D d = null; return d; } return Local(); } } }")]
    public void UsingLocalsLambdasAndLocalFunctionsAreRetained(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }

    [Test]
    public void BaseTypesAndGenericConstraintsReduceInSameNamespace()
    {
        const string source = """
            namespace Example
            {
                public interface IBase {}
                public class Base {}
                public class Derived : global::Example.Base, global::Example.IBase
                {
                    public void M<T>(T value) where T : global::Example.IBase {}
                }
                public delegate void Handler<T>(T value) where T : global::Example.Base;
            }
            """;

        var expected = source
            .Replace("global::Example.IBase", "IBase")
            .Replace("global::Example.Base", "Base");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }
}
