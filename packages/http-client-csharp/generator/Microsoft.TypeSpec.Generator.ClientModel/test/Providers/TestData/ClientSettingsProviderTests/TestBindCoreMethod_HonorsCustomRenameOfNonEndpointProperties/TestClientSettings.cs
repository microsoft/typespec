#nullable disable

using Microsoft.TypeSpec.Generator.Customizations;

namespace SampleNamespace
{
    public partial class TestClientSettings
    {
        [CodeGenMember("EnableRetry")]
        public bool? RetryEnabled { get; set; }

        [CodeGenMember("ConnectionString")]
        public string StorageConnectionString { get; set; }

        [CodeGenMember("Options")]
        public TestClientOptions ClientOptions { get; set; }
    }
}
