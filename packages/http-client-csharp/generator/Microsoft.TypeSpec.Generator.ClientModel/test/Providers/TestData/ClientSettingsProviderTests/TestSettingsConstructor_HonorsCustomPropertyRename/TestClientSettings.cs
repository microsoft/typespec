#nullable disable

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleNamespace
{
    public partial class TestClientSettings
    {
        [CodeGenMember("Endpoint")]
        public Uri ServiceUri { get; set; }

        [CodeGenMember("EnableRetry")]
        public bool? RetryEnabled { get; set; }

        [CodeGenMember("Options")]
        public TestClientOptions ClientOptions { get; set; }
    }
}
