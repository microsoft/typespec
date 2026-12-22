#nullable disable

using System.ClientModel.Primitives;

namespace Sample
{
    public partial class TestServiceOptions : ClientPipelineOptions
    {
        internal string Version { get; }

        public enum ServiceVersion
        {
            V1_0_0 = 1
        }
    }
}
