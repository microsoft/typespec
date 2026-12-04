// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class LocalAndInheritanceReductionTests
{
    [Test]
    public void OrdinaryMethodLocalsReduceScalarArrayAndNullableTypes()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected, nullableContext: NullableContextOptions.Enable);
    }

    [TestCase("namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { public void M() { using global::Example.D d = new D(); } } }", "namespace Example { public class D : System.IDisposable { public void Dispose() {} } public class C { public void M() { using D d = new D(); } } }")]
    [TestCase("namespace Example { public class D {} public class C { public System.Func<object> M() => () => { global::Example.D d = null; return d; }; } }", "namespace Example { public class D {} public class C { public System.Func<object> M() => () => { D d = null; return d; }; } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() { object Local() { global::Example.D d = null; return d; } return Local(); } } }", "namespace Example { public class D {} public class C { public object M() { object Local() { D d = null; return d; } return Local(); } } }")]
    public void UsingLocalsLambdasAndLocalFunctionsAreReduced(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void BaseTypesAndGenericConstraintsReduceInSameNamespace()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }
}
