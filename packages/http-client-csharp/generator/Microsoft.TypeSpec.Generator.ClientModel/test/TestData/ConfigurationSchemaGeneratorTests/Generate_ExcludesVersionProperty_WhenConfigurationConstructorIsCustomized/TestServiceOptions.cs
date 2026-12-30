#nullable disable

using System.ClientModel.Primitives;
using Microsoft.Extensions.Configuration;

namespace Sample
{
    public partial class TestServiceOptions : ClientPipelineOptions
    {
        internal TestServiceOptions(IConfigurationSection section) : base(section)
        {
            if (section["Audience"] is string audience)
            {
                Audience = audience;
            }
        }

        public string Audience { get; set; }
    }
}
