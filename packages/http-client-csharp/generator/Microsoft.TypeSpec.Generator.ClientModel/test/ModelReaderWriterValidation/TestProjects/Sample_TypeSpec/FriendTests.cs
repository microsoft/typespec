// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

extern alias SampleTypeSpecNetStandard;

using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;
using SampleTypeSpec.Models.Custom;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.ModelReaderWriterValidation.TestProjects.Sample_TypeSpec
{
    internal class FriendTests : LocalModelJsonTests<Friend>
    {
        protected override string JsonPayload => File.ReadAllText(ModelTestHelper.GetLocation("TestData/Friend/Friend.json"));
        protected override string WirePayload => File.ReadAllText(ModelTestHelper.GetLocation("TestData/Friend/FriendWireFormat.json"));
        protected override Friend ToModel(ClientResult result) => (Friend)result;
        protected override BinaryContent ToBinaryContent(Friend model) => model;

        [Test]
        public void DeeplyNestedUnknownPropertyRoundTripsOnNetStandard20()
        {
            var targetFramework = typeof(SampleTypeSpecNetStandard::SampleTypeSpec.Models.Custom.Friend).Assembly
                .GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
            Assert.That(targetFramework, Is.EqualTo(".NETStandard,Version=v2.0"));

            var deepValue = new string('[', 80) + "0" + new string(']', 80);
            var payload = JsonPayload.Replace("\"extra\": \"stuff\"", $"\"extra\": {deepValue}", StringComparison.Ordinal);
            Assert.That(payload, Does.Contain(deepValue));

            var options = new ModelReaderWriterOptions("J");
            var model = ModelReaderWriter.Read<SampleTypeSpecNetStandard::SampleTypeSpec.Models.Custom.Friend>(
                BinaryData.FromString(payload),
                options,
                SampleTypeSpecNetStandard::SampleTypeSpec.SampleTypeSpecContext.Default)!;
            var written = ModelReaderWriter.Write(
                model,
                options,
                SampleTypeSpecNetStandard::SampleTypeSpec.SampleTypeSpecContext.Default);

            using var document = JsonDocument.Parse(written, new JsonDocumentOptions { MaxDepth = 256 });
            Assert.That(document.RootElement.GetProperty("extra").GetRawText(), Is.EqualTo(deepValue));
        }

        protected override void CompareModels(Friend model, Friend model2, string format)
        {
            Assert.AreEqual(model.Name, model2.Name);

            if (format == "J")
            {
                var rawData = GetRawData(model);
                var rawData2 = GetRawData(model2);
                Assert.IsNotNull(rawData);
                Assert.IsNotNull(rawData2);
                Assert.AreEqual(rawData.Count, rawData2.Count);
                Assert.AreEqual(rawData["extra"].ToObjectFromJson<string>(), rawData2["extra"].ToObjectFromJson<string>());
            }
        }

        protected override void VerifyModel(Friend model, string format)
        {
            Assert.AreEqual("friendModel", model.Name);

            var rawData = GetRawData(model);
            Assert.IsNotNull(rawData);
            if (format == "J")
            {
                Assert.AreEqual("stuff", rawData["extra"].ToObjectFromJson<string>());
            }
        }
    }
}
