if ((element.ValueKind == global::System.Text.Json.JsonValueKind.Null))
{
    return null;
}
global::Sample.Models.ContentSafetyConfiguration contentFilterConfiguration = default;
global::System.Collections.Generic.IDictionary<string, global::System.BinaryData> additionalBinaryDataProperties = new global::Sample.ChangeTrackingDictionary<string, global::System.BinaryData>();
foreach (var prop in element.EnumerateObject())
{
    if (prop.NameEquals("rai_config"u8))
    {
        if ((prop.Value.ValueKind == global::System.Text.Json.JsonValueKind.Null))
        {
            continue;
        }
        contentFilterConfiguration = global::Sample.Models.ContentSafetyConfiguration.DeserializeContentSafetyConfiguration(prop.Value, options);
        continue;
    }
    if ((options0.Format != "W"))
    {
        additionalBinaryDataProperties.Add(prop.Name, prop.Value.GetUtf8Bytes());
    }
}
return new global::Sample.Models.ToolboxPolicies(contentFilterConfiguration, additionalBinaryDataProperties);
