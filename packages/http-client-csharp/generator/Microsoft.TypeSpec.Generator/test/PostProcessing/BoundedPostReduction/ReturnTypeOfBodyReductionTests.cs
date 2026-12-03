// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class ReturnTypeOfBodyReductionTests
{
    [Test]
    public void NonObservedPrivateHelperReducesSeedAndTypeOfOperandWithoutDuplicateEdit()
    {
        const string source = """
            using System;
            namespace Example
            {
                public class C
                {
                    public Exception Witness;
                    public object M(object value)
                    {
                        global::System.Exception seed = default;
                        return Pass(typeof(global::System.Exception));
                    }
                    private object Pass(object value) => value;
                }
            }
            """;

        var expected = source.Replace("global::System.Exception", "Exception");
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void CallerArgumentExpressionHelperRetainsObservedOperandWhileReducingIndependentSeed()
    {
        const string source = """
            using System;
            using System.Runtime.CompilerServices;
            namespace Example
            {
                public class C
                {
                    public object M(object value)
                    {
                        global::System.Exception seed = default;
                        return Capture(typeof(global::System.Exception));
                    }
                    private object Capture(object value, [CallerArgumentExpression("value")] string expr = null) => expr;
                }
            }
            """;

        var expected = source.Replace(
            "global::System.Exception seed = default;",
            "Exception seed = default;");
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }
}
