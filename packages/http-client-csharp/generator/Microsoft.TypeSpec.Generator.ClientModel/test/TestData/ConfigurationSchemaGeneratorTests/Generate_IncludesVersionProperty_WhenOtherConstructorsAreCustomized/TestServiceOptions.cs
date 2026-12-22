#nullable disable

using System.ClientModel.Primitives;

namespace Sample
{
    public partial class TestServiceOptions : ClientPipelineOptions
    {
        public TestServiceOptions(string audience) : this()
        {
            Audience = audience;
        }

        public string Audience { get; set; }
    }
}
