// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class HybridGenericArgumentAndCrefTests
{
    [Test]
    public void NestedGenericTypeArgumentsAndOuterNamesReduceTogetherInSingleBatch()
    {
        const string source = """
            using System.Collections.Generic;
            namespace Example
            {
                public class Foo {}
                public class Box<T> {}
                public class C
                {
                    public global::System.Collections.Generic.Dictionary<string, global::Example.Box<global::Example.Foo>> Map { get; } =
                        new global::System.Collections.Generic.Dictionary<string, global::Example.Box<global::Example.Foo>>();
                }
            }
            """;

        var expected = source
            .Replace("global::System.Collections.Generic.Dictionary", "Dictionary")
            .Replace("global::Example.Box", "Box")
            .Replace("global::Example.Foo", "Foo");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void SourceObservedGenericTypeArgumentsAreRetained()
    {
        const string nameofSource = """
            using System.Collections.Generic;
            namespace Example
            {
                public class Foo {}
                public class C
                {
                    public string M() => nameof(global::System.Collections.Generic.List<global::Example.Foo>);
                }
            }
            """;

        BoundedPostReductionTestHelpers.AssertRewrite(nameofSource, nameofSource);

        const string attributeSource = """
            using System;
            using System.Runtime.CompilerServices;
            namespace Example
            {
                public class Foo {}
                public class Box<T> {}
                public sealed class CaptureAttribute : Attribute
                {
                    public CaptureAttribute(Type value, [CallerArgumentExpression("value")] string text = null) { }
                }
                [Capture(typeof(Box<global::Example.Foo>))]
                public class C {}
            }
            """;

        BoundedPostReductionTestHelpers.AssertRewrite(attributeSource, attributeSource);
    }

    [Test]
    public void XmlTypeAndMemberCrefReferencesReduceSafelyIncludingTopLevelTypeDocComment()
    {
        const string source = """
            using System;
            namespace Example
            {
                public class Other {}
                /// <summary><see cref="global::Example.Other"/></summary>
                public class Cat
                {
                    public string Name { get; set; }
                    /// <summary><see cref="global::Example.Cat"/> and <see cref="global::Example.Cat.Name"/></summary>
                    /// <exception cref="global::System.ArgumentNullException">null</exception>
                    public void Speak() {}
                }
            }
            """;

        var expected = source
            .Replace("global::Example.Other", "Other")
            .Replace("global::Example.Cat", "Cat")
            .Replace("global::System.ArgumentNullException", "ArgumentNullException");

        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [Test]
    public void ShadowedXmlCrefIsRetained()
    {
        const string source = """
            namespace Example
            {
                public class Cat {}
                public class Outer
                {
                    public class Cat {}
                    /// <summary><see cref="global::Example.Cat"/></summary>
                    public void M() {}
                }
            }
            """;

        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }
}
