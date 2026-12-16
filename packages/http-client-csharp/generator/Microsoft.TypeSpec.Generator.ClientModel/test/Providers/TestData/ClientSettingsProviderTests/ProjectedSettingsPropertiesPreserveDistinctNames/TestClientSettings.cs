using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    public partial class TestClientSettings
    {
        [CodeGenMember("Tenant")]
        public string IPAddress { get; set; }
    }
}
