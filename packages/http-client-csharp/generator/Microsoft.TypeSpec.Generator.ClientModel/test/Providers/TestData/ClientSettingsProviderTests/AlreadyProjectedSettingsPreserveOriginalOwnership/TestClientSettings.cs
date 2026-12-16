using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    public partial class TestClientSettings
    {
        [CodeGenMember("Tenant")]
        public string SourceIOStream { get; set; }
    }
}
