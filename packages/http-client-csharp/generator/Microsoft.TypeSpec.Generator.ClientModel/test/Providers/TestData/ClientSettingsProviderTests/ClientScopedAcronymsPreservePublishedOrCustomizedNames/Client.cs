#nullable disable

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
        public string SourceIoStream { get; set; }
    }

    public partial class TestClientOptions
    {
        public string DefaultIoStream { get; set; }
    }
}
