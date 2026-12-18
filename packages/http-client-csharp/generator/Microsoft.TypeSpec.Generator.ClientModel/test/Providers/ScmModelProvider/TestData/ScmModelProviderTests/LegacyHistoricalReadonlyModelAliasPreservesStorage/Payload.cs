using System;
using System.Collections.Generic;
namespace Sample.Models
{
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        [WirePath("properties.error")]
        public Uri LegacyError { get; }

        internal Payload(Uri legacyError, IDictionary<string, BinaryData> serializedAdditionalRawData)
        {
            LegacyError = legacyError;
            _additionalBinaryDataProperties = serializedAdditionalRawData;
        }
    }
}
