// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

public class AttributeAndCrefReductionTests
{
    [TestCase(
        "using System; namespace Example { [global::System.ObsoleteAttribute(\"msg\")] public class C {} }",
        "using System; namespace Example { [Obsolete(\"msg\")] public class C {} }")]
    [TestCase(
        "using System.ComponentModel; namespace Example { [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)] public class C {} }",
        "using System.ComponentModel; namespace Example { [EditorBrowsable(EditorBrowsableState.Never)] public class C {} }")]
    [TestCase(
        "using System; namespace Example { public class D {} public class TagAttribute : Attribute { public TagAttribute(Type t) {} } [global::Example.TagAttribute(typeof(global::Example.D))] public class C {} }",
        "using System; namespace Example { public class D {} public class TagAttribute : Attribute { public TagAttribute(Type t) {} } [Tag(typeof(D))] public class C {} }")]
    [TestCase(
        "using System; namespace Example { public class TagAttribute<T> : Attribute {} [global::Example.TagAttribute<int>] public class C {} }",
        "using System; namespace Example { public class TagAttribute<T> : Attribute {} [Tag<int>] public class C {} }")]
    [TestCase(
        "using System; namespace Example { public class Tag : Attribute {} public class TagAttribute : Attribute {} [global::Example.TagAttribute] public class C {} }",
        "using System; namespace Example { public class Tag : Attribute {} public class TagAttribute : Attribute {} [TagAttribute] public class C {} }")]
    [TestCase(
        "using System; namespace Example { public class Attribute : System.Attribute {} [global::Example.Attribute] public class C {} }",
        "using System; namespace Example { public class Attribute : System.Attribute {} [Attribute] public class C {} }")]
    [TestCase(
        "using System; namespace Example { public enum Mode { Fast } public class TagAttribute : Attribute { public Mode Prop { get; set; } } [global::Example.TagAttribute(Prop = global::Example.Mode.Fast)] public class C {} }",
        "using System; namespace Example { public enum Mode { Fast } public class TagAttribute : Attribute { public Mode Prop { get; set; } } [Tag(Prop = Mode.Fast)] public class C {} }")]
    [TestCase(
        "using System; namespace Example { public class D {} public class TagAttribute : Attribute { public TagAttribute(Type[] ts) {} } [global::Example.TagAttribute(new[] { typeof(global::Example.D) })] public class C {} }",
        "using System; namespace Example { public class D {} public class TagAttribute : Attribute { public TagAttribute(Type[] ts) {} } [Tag(new[] { typeof(D) })] public class C {} }")]
    public void ReducesAttributeNamesAndArguments(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }

    [TestCase(
        "using System.Runtime.CompilerServices; using System; namespace Example { public class D {} public class CapAttribute : Attribute { public CapAttribute(Type t, [CallerArgumentExpression(\"t\")] string e = \"\") {} } [Cap(typeof(global::Example.D))] public class C {} }")]
    [TestCase(
        "using System; namespace Example { public class TagAttribute : Attribute {} public class C { private class TagAttribute : Attribute {} [global::Example.TagAttribute] public void M() {} } }")]
    [TestCase(
        "using System; namespace Example { public class TagAttribute : Attribute {} [global::Example./* keep */TagAttribute] public class C {} }")]
    [TestCase(
        "namespace Example { public class Cat { public void Feed(int x) {} } /// <summary><see cref=\"global::Example./* keep */Cat.Feed(int)\"/></summary>\npublic class C {} }")]
    [TestCase(
        "using System; using System.Text.Json; namespace Example { /// <summary><see cref=\"global::System.BinaryData.FromObjectAsJson{T}(T, global::System.Text.Json.JsonSerializerOptions?)\"/></summary>\npublic class C {} }")]
    public void RetainsObservedShadowedAndTriviaProtectedAttributesAndCrefs(string source)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, source);
    }

    [TestCase(
        "namespace Example { public class Food {} public class Cat { public void Feed(Food f) {} } /// <summary><see cref=\"global::Example.Cat.Feed(global::Example.Food)\"/></summary>\npublic class C {} }",
        "namespace Example { public class Food {} public class Cat { public void Feed(Food f) {} } /// <summary><see cref=\"Cat.Feed(Food)\"/></summary>\npublic class C {} }")]
    [TestCase(
        "using System.Collections.Generic; namespace Example { /// <summary><see cref=\"global::System.Collections.Generic.IList{T}\"/></summary>\npublic class C {} }",
        "using System.Collections.Generic; namespace Example { /// <summary><see cref=\"IList{T}\"/></summary>\npublic class C {} }")]
    [TestCase(
        "namespace Example { public class Box<T> { public void Put(T x) {} } /// <summary><see cref=\"global::Example.Box{T}.Put(T)\"/></summary>\npublic class C {} }",
        "namespace Example { public class Box<T> { public void Put(T x) {} } /// <summary><see cref=\"Box{T}.Put(T)\"/></summary>\npublic class C {} }")]
    [TestCase(
        "namespace Example.Sub { public class D {} } namespace Example { /// <summary><see cref=\"global::Example.Sub\"/></summary>\npublic class C {} }",
        "namespace Example.Sub { public class D {} } namespace Example { /// <summary><see cref=\"Sub\"/></summary>\npublic class C {} }")]
    [TestCase(
        "namespace Example { public class D {} public class Box<T> {} /// <summary><see cref=\"global::Example.Box{global::Example.D}\"/></summary>\npublic class C {} }",
        "namespace Example { public class D {} public class Box<T> {} /// <summary><see cref=\"Box{D}\"/></summary>\npublic class C {} }")]
    [TestCase(
        "namespace Example { public class Food {} public class Cat { public Cat(Food f) {} } /// <summary><see cref=\"global::Example.Cat.Cat(global::Example.Food)\"/></summary>\npublic class C {} }",
        "namespace Example { public class Food {} public class Cat { public Cat(Food f) {} } /// <summary><see cref=\"Cat.Cat(Food)\"/></summary>\npublic class C {} }")]
    public void ReducesGenericParameterizedAndNamespaceXmlCrefs(string source, string expected)
    {
        BoundedPostReductionTestHelpers.AssertRewrite(source, expected);
    }
}
