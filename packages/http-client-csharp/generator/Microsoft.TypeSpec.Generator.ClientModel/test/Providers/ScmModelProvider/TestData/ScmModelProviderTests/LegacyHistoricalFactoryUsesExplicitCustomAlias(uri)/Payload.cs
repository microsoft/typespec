using System;
using Microsoft.TypeSpec.Generator.Customizations;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        [WirePath("settings.value")]
        public Uri LegacyValue
        {
            get => Settings is null || Settings.Value is null ? null : new Uri(Settings.Value);
            set
            {
                Settings ??= new Settings();
                Settings.Value = value?.AbsoluteUri;
            }
        }
    }
}
