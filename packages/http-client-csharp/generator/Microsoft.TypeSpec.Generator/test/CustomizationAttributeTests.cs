// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests
{
    public class CustomizationAttributeTests
    {
        [Test]
        public void AttributeConstructorsEmitUnqualifiedPropertyAssignments()
        {
            MockHelpers.LoadMockGenerator();
            var type = new TypeProviderWriter(new CodeGenTypeAttributeDefinition()).Write().Content;
            var suppress = new TypeProviderWriter(new CodeGenSuppressAttributeDefinition()).Write().Content;
            var serialization = new TypeProviderWriter(new CodeGenSerializationAttributeDefinition()).Write().Content;

            StringAssert.Contains("OriginalName = originalName;", type);
            StringAssert.DoesNotContain("this.OriginalName =", type);
            StringAssert.Contains("Member = member;", suppress);
            StringAssert.DoesNotContain("this.Member =", suppress);
            StringAssert.Contains("Parameters = parameters;", suppress);
            StringAssert.DoesNotContain("this.Parameters =", suppress);
            StringAssert.Contains("PropertyName = propertyName;", serialization);
            StringAssert.DoesNotContain("this.PropertyName =", serialization);
            StringAssert.Contains("SerializationName = serializationName;", serialization);
            StringAssert.DoesNotContain("this.SerializationName =", serialization);
        }

        [Test]
        public void CodeGenMemberAttributeEmitted()
        {
            var codeGenMemberAttribute = new CodeGenMemberAttribute("PropertyName");
            Assert.AreEqual("PropertyName", codeGenMemberAttribute.OriginalName);
        }

        [Test]
        public void CodeGenSerializationAttributeEmitted()
        {
            var codeGenMemberAttribute = new CodeGenSerializationAttribute("PropertyName")
            {
                SerializationValueHook = "Foo",
                DeserializationValueHook = "Bar",
                SerializationName = "Baz",
            };
            Assert.AreEqual("PropertyName", codeGenMemberAttribute.PropertyName);
            Assert.AreEqual("Foo", codeGenMemberAttribute.SerializationValueHook);
            Assert.AreEqual("Bar", codeGenMemberAttribute.DeserializationValueHook);
            Assert.AreEqual("Baz", codeGenMemberAttribute.SerializationName);
        }

        [Test]
        public void CodeGenSuppressAttributeEmitted()
        {
            var codeGenSuppressAttribute = new CodeGenSuppressAttribute("PropertyName", typeof(string), typeof(int));
            Assert.AreEqual("PropertyName", codeGenSuppressAttribute.Member);
            Assert.AreEqual(new[] { typeof(string), typeof(int) }, codeGenSuppressAttribute.Parameters);
        }

        [Test]
        public void CodeGenTypeAttributeEmitted()
        {
            var codeGenTypeAttribute = new CodeGenTypeAttribute("PropertyName");
            Assert.AreEqual("PropertyName", codeGenTypeAttribute.OriginalName);
        }
    }
}
