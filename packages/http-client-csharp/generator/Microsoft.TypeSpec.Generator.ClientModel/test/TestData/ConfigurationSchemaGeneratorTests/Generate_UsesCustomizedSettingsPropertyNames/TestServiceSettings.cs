#nullable disable

using System;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    public partial class TestServiceSettings
    {
        [CodeGenMember("Endpoint")]
        public Uri ServiceUri { get; set; }

        [CodeGenMember("EnableRetry")]
        public bool? RetryEnabled { get; set; }

        [CodeGenMember("ConnectionString")]
        public string StorageConnectionString { get; set; }

        [CodeGenMember("Options")]
        public TestServiceOptions ClientOptions { get; set; }
    }
}
