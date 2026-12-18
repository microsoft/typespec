// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReviewInheritedExplicitRuntime
    {
        public static void Run()
        {
            var patch = new IssueTestResourcePatch { DisplayName = "display", InnerValue = "nested", InnerFlag = true, UpdateOnlyValue = "update" };
            Assert.AreEqual("nested", patch.InnerValue);
            var json = ((IPersistableModel<IssueTestResourcePatch>)patch).Write(new ModelReaderWriterOptions("W")).ToString();
            Assert.That(json, Does.Contain("\"nestedConfig\":{\"innerValue\":\"nested\",\"innerFlag\":true}"));
            Assert.That(json, Does.Contain("\"updateOnlyValue\":\"update\""));
            var parent = new IssueTestBaseProperties { InnerValue = "base", InnerFlag = false };
            Assert.AreEqual("base", parent.InnerValue);
            Assert.AreEqual(false, parent.InnerFlag);
        }
    }
}
