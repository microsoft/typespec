// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class HybridGenericArgumentAndCrefTests
{
    [Test]
    public void NestedGenericTypeArgumentsAndOuterNamesReduceTogetherInSingleBatch()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void SourceObservedGenericTypeArgumentsAreRetained()
    {
        var nameofSource = Helpers.GetExpectedFromFile("nameof");
        BoundedPostReductionTestHelpers.AssertRewrite(nameofSource, nameofSource);

        var attributeSource = Helpers.GetExpectedFromFile("attribute");
        BoundedPostReductionTestHelpers.AssertRewrite(attributeSource, attributeSource);
    }

    [Test]
    public void XmlTypeAndMemberCrefReferencesReduceSafelyIncludingTopLevelTypeDocComment()
    {
        var source = Helpers.GetExpectedFromFile("input");
        var expected = Helpers.GetExpectedFromFile("expected");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void ShadowedXmlCrefIsRetained()
    {
        var source = Helpers.GetExpectedFromFile();
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }
}
