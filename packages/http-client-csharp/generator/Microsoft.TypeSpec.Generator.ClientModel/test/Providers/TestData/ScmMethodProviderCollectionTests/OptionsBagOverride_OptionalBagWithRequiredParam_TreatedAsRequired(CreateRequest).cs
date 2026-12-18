internal global::System.ClientModel.Primitives.PipelineMessage CreateGetWidgetRequest(string id, int count, string filter, global::System.ClientModel.Primitives.RequestOptions options)
{
    global::Sample.ClientUriBuilder uri = new global::Sample.ClientUriBuilder();
    uri.Reset(_endpoint);
    uri.AppendQuery("count", global::Sample.TypeFormatters.ConvertToString(count), true);
    if ((filter != null))
    {
        uri.AppendQuery("filter", filter, true);
    }
    global::System.ClientModel.Primitives.PipelineMessage message = Pipeline.CreateMessage(uri.ToUri(), "GET", PipelineMessageClassifier200);
    global::System.ClientModel.Primitives.PipelineRequest request = message.Request;
    message.Apply(options);
    return message;
}
