#nullable disable

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    public partial class TestClient
    {
        public TestClient(System.Uri endpoint, string sourceIoStream, TestClientOptions options = null)
        {
        }

        public TestClient(System.Uri endpoint, string sourceIoStream)
        {
        }
    }

    public partial class TestClientSettings
    {
        [CodeGenMember("SourceIoStream")]
        public string CustomIoStream { get; set; }
    }

    public partial class TestClientOptions
    {
        [CodeGenMember("DefaultIoStream")]
        public string CustomDefaultIoStream { get; set; }
    }
}
