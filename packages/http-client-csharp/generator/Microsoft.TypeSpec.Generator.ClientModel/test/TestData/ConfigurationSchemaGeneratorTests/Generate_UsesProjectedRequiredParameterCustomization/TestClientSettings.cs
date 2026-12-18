using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample
{
    public partial class TestClientSettings
    {
        [CodeGenMember("IOStream")]
        public string CustomStream { get; set; }
    }
}
