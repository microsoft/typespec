using System;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        [WirePath("settings.value")]
        public Uri LegacyValue
        {
            get => Settings?.Value is { } value ? new Uri(value) : null;
            set
            {
                Settings ??= new Settings();
                Settings.Value = value?.AbsoluteUri;
            }
        }
    }
}
