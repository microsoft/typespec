using System;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        [WirePath("settings.middle.value")]
        public Uri FirstValue
        {
            get => null;
            set => throw new InvalidOperationException("Ambiguous full-path setter invoked.");
        }

        [WirePath("settings.value")]
        public Uri SecondValue
        {
            get => null;
            set => throw new InvalidOperationException("Ambiguous compressed-path setter invoked.");
        }
    }
}
