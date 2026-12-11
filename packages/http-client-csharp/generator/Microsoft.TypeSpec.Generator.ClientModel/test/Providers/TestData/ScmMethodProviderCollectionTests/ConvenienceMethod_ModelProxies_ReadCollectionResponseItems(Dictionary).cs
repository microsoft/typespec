global::System.ClientModel.ClientResult result = this.GetItems(cancellationToken.ToRequestOptions());
global::System.Collections.Generic.IDictionary<string, global::Sample.Models.Item> value = new global::System.Collections.Generic.Dictionary<string, global::Sample.Models.Item>();
global::System.BinaryData data = result.GetRawResponse().Content;
using global::System.Text.Json.JsonDocument document = global::System.Text.Json.JsonDocument.Parse(data);
foreach (var item in document.RootElement.EnumerateObject())
{
    global::Sample.Models.Item item0 = _modelReaderWriterOptions.ShouldReadThroughProxy<global::Sample.Models.Item>(global::Sample.SampleContext.Default) ? global::System.ClientModel.Primitives.ModelReaderWriter.Read<global::Sample.Models.Item>(item.Value.GetUtf8Bytes(), _modelReaderWriterOptions, global::Sample.SampleContext.Default) : global::Sample.Models.Item.DeserializeItem(item.Value, _modelReaderWriterOptions);
    value.Add(item.Name, item0);
}
return global::System.ClientModel.ClientResult.FromValue(((global::System.Collections.Generic.IReadOnlyDictionary<string, global::Sample.Models.Item>)value), result.GetRawResponse());
