using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    public partial class TestClientOptions
    {
        [CodeGenMember("Tenant")]
        public string SourceIOStream;
    }
}
