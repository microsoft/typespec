using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    [CodeGenType("TestClient")]
    internal partial class TestClient
    {
        private void CallMethods()
        {
            GetHTTPClient(sourceIoStream: "stream", sourceIPAddress: "address");
            GetIPAddress();
        }

        private static bool VerifyOptions()
        {
            var options = new TestClientOptions
            {
                SourceIoStream = "stream",
                SourceIpAddress = "address",
                CustomIoStream = "custom"
            };
            return options.SourceIoStream == "stream" && options.SourceIpAddress == "address" && options.CustomIoStream == "custom";
        }
    }

    [CodeGenType("TestClientOptions")]
    internal partial class TestClientOptions
    {
    }
}
