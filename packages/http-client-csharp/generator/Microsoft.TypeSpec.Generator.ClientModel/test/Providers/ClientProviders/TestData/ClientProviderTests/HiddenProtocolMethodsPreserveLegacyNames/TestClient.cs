namespace Sample
{
    public partial class TestClient
    {
        private void CallInternalProtocol()
        {
            GetHTTPClient(sourceIoStream: "stream", sourceIPAddress: "address");
        }
    }
}
