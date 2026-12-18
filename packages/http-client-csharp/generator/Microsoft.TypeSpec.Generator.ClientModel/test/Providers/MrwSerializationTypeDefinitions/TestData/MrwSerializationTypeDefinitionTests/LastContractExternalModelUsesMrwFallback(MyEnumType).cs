internal static global::Sample.Models.A2AToolboxTool DeserializeA2AToolboxTool(global::System.Text.Json.JsonElement element, global::System.ClientModel.Primitives.ModelReaderWriterOptions options)
{
    if ((element.ValueKind == global::System.Text.Json.JsonValueKind.Null))
    {
        return null;
    }
    global::Test.External.Models.MyEnumType toolConfig = default;
    global::System.Collections.Generic.IDictionary<string, global::Test.External.Models.MyEnumType> toolConfigs = default;
    global::System.Collections.Generic.IDictionary<string, global::System.BinaryData> additionalBinaryDataProperties = new global::Sample.ChangeTrackingDictionary<string, global::System.BinaryData>();
    foreach (var prop in element.EnumerateObject())
    {
        if (prop.NameEquals("toolConfig"u8))
        {
            if ((prop.Value.ValueKind == global::System.Text.Json.JsonValueKind.Null))
            {
                continue;
            }
            toolConfig = new global::Test.External.Models.MyEnumType(prop.Value.GetString());
            continue;
        }
        if (prop.NameEquals("toolConfigs"u8))
        {
            if ((prop.Value.ValueKind == global::System.Text.Json.JsonValueKind.Null))
            {
                continue;
            }
            global::System.Collections.Generic.Dictionary<string, global::Test.External.Models.MyEnumType> dictionary = new global::System.Collections.Generic.Dictionary<string, global::Test.External.Models.MyEnumType>();
            foreach (var prop0 in prop.Value.EnumerateObject())
            {
                dictionary.Add(prop0.Name, new global::Test.External.Models.MyEnumType(prop0.Value.GetString()));
            }
            toolConfigs = dictionary;
            continue;
        }
        if ((options.Format != "W"))
        {
            additionalBinaryDataProperties.Add(prop.Name, prop.Value.GetUtf8Bytes());
        }
    }
    return new global::Sample.Models.A2AToolboxTool(toolConfig, (toolConfigs ?? new global::Sample.ChangeTrackingDictionary<string, global::Test.External.Models.MyEnumType>()), additionalBinaryDataProperties);
}
protected virtual void JsonModelWriteCore(global::System.Text.Json.Utf8JsonWriter writer, global::System.ClientModel.Primitives.ModelReaderWriterOptions options)
{
    string format = (options.Format == "W") ? ((global::System.ClientModel.Primitives.IPersistableModel<global::Sample.Models.A2AToolboxTool>)this).GetFormatFromOptions(options) : options.Format;
    if ((format != "J"))
    {
        throw new global::System.FormatException($"The model {nameof(global::Sample.Models.A2AToolboxTool)} does not support writing '{format}' format.");
    }
    writer.WritePropertyName("toolConfig"u8);
    writer.WriteStringValue(ToolConfig.ToString());
    if (global::Sample.Optional.IsCollectionDefined(ToolConfigs))
    {
        writer.WritePropertyName("toolConfigs"u8);
        writer.WriteStartObject();
        foreach (var item in ToolConfigs)
        {
            writer.WritePropertyName(item.Key);
            writer.WriteStringValue(item.Value.ToString());
        }
        writer.WriteEndObject();
    }
    if (((options.Format != "W") && (_additionalBinaryDataProperties != null)))
    {
        foreach (var item in _additionalBinaryDataProperties)
        {
            writer.WritePropertyName(item.Key);
#if NET6_0_OR_GREATER
            writer.WriteRawValue(item.Value);
#else
            using (global::System.Text.Json.JsonDocument document = global::System.Text.Json.JsonDocument.Parse(item.Value, global::Sample.ModelSerializationExtensions.JsonDocumentOptions))
            {
                global::System.Text.Json.JsonSerializer.Serialize(writer, document.RootElement);
            }
#endif
        }
    }
}
