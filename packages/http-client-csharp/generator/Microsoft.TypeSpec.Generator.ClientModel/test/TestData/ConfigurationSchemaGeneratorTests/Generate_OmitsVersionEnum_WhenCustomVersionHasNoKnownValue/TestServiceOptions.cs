#nullable disable

using System.ClientModel.Primitives;

namespace Sample
{
    public partial class TestServiceOptions : ClientPipelineOptions
    {
        public enum ServiceVersion
        {
            V2022_05_13 = 1,
            V2026_02_23 = 2
        }
    }
}
