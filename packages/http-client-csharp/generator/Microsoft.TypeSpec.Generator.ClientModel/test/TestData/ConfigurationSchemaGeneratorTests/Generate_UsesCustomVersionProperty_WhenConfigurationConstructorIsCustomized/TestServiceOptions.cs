#nullable disable

using System.ClientModel.Primitives;
using Microsoft.Extensions.Configuration;

namespace Sample
{
    public partial class TestServiceOptions : ClientPipelineOptions
    {
        internal TestServiceOptions(IConfigurationSection section) : base(section)
        {
            if (section["Version"] is string version)
            {
                Version = version;
            }
        }

        public string Version { get; set; }
        public string Audience { get; set; }
    }
}
