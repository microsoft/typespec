using System;
using System.Collections.Generic;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        [WirePath("properties.properties")]
        public IReadOnlyDictionary<string, string> Properties { get; }
    }
}
