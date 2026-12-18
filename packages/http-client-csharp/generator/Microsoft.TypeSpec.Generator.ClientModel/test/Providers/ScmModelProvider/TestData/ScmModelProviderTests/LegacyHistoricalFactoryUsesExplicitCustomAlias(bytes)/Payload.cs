using System;
using Microsoft.TypeSpec.Generator.Customizations;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        [WirePath("settings.value")]
        public byte[] LegacyValue
        {
            get => Settings?.Value?.ToArray();
            set
            {
                Settings ??= new Settings();
                Settings.Value = value is null ? null : BinaryData.FromBytes(value);
            }
        }
    }
}
