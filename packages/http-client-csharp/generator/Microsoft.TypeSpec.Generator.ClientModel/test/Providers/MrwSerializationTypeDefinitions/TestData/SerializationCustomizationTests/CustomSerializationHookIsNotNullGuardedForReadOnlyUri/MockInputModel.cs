using SampleTypeSpec;
using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSerialization(nameof(Link), SerializationValueHook = nameof(SerializationMethod))]
    public partial class MockInputModel
    {
        private void SerializationMethod(Utf8JsonWriter writer, ModelReaderWriterOptions options)
            => writer.WriteStringValue(Link?.OriginalString ?? "");
    }
}
