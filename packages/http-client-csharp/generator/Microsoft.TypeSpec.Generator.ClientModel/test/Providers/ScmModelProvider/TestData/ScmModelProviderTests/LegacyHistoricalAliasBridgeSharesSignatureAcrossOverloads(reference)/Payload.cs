using System;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }
    public partial class Payload
    {
        [WirePath("settings.first")]
        public Uri First
        {
            get => Settings?.First is null ? null : new Uri(Settings.First);
            set { Settings ??= new Settings(); Settings.First = value?.AbsoluteUri; }
        }
        [WirePath("settings.second")]
        public Uri Second
        {
            get => Settings?.Second is null ? null : new Uri(Settings.Second);
            set { Settings ??= new Settings(); Settings.Second = value?.AbsoluteUri; }
        }
    }
}
