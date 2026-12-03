// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Linq;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Moq;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.Definitions
{
    public class MultiPartFormDataBinaryContentDefinitionTests
    {
        [Test]
        public void AddOverloadsForwardWithoutThisQualifier()
        {
            MockHelpers.LoadMockGenerator();
            var content = new TypeProviderWriter(new MultiPartFormDataBinaryContentDefinition()).Write().Content;
            StringAssert.Contains("Add(new global::System.Net.Http.StringContent(content), name, filename, contentType);", content);
            StringAssert.DoesNotContain("this.Add(", content);
        }

        [Test]
        public void WriteToMethodIsCorrectlyDefined()
        {
            MockHelpers.LoadMockGenerator();

            var multiPartFormData = new MultiPartFormDataBinaryContentDefinition();
            Assert.AreEqual("MultiPartFormDataBinaryContent", multiPartFormData.Name);
            Assert.IsNotNull(multiPartFormData.Methods);
            var writeToMethod = multiPartFormData.Methods.Single(m => m.Signature.Name == "WriteTo");
            Assert.IsNotNull(writeToMethod);
            Assert.IsNotNull(writeToMethod.BodyStatements);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), writeToMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void WriteToAsyncMethodIsCorrectlyDefined()
        {
            MockHelpers.LoadMockGenerator();

            var multiPartFormData = new MultiPartFormDataBinaryContentDefinition();
            Assert.AreEqual("MultiPartFormDataBinaryContent", multiPartFormData.Name);
            Assert.IsNotNull(multiPartFormData.Methods);
            var writeToMethod = multiPartFormData.Methods.Single(m => m.Signature.Name == "WriteToAsync");
            Assert.IsNotNull(writeToMethod);
            Assert.IsNotNull(writeToMethod.BodyStatements);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), writeToMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void NameRespectsRequestContentType()
        {
            MockHelpers.LoadMockGenerator(requestContentApi: TestRequestContentApi.Instance);
            var multiPartFormData = new MultiPartFormDataBinaryContentDefinition();

            Assert.AreEqual("MultiPartFormDataTestRequestContent", multiPartFormData.Name);
        }
    }
}
