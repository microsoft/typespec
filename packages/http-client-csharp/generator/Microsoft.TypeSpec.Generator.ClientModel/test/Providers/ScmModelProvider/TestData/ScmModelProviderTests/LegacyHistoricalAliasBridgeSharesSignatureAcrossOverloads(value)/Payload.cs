using System;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }
    public partial class Payload
    {
        [WirePath("settings.first")]
        public int First
        {
            get => Settings?.First is null ? 0 : int.Parse(Settings.First);
            set { Settings ??= new Settings(); Settings.First = value.ToString(); }
        }
        [WirePath("settings.second")]
        public int Second
        {
            get => Settings?.Second is null ? 0 : int.Parse(Settings.Second);
            set { Settings ??= new Settings(); Settings.Second = value.ToString(); }
        }
    }
}
