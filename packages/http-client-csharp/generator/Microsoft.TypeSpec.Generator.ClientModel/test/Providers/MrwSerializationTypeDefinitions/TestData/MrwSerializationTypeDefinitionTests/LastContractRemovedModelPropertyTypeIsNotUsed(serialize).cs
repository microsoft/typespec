string format = (options.Format == "W") ? ((global::System.ClientModel.Primitives.IPersistableModel<global::Sample.Models.ToolboxPolicies>)this).GetFormatFromOptions(options) : options.Format;
if ((format != "J"))
{
    throw new global::System.FormatException($"The model {nameof(global::Sample.Models.ToolboxPolicies)} does not support writing '{format}' format.");
}
if (global::Sample.Optional.IsDefined(ContentFilterConfiguration))
{
    writer.WritePropertyName("rai_config"u8);
    writer.WriteObjectValue<global::Sample.Models.ContentSafetyConfiguration>(ContentFilterConfiguration, options);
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
