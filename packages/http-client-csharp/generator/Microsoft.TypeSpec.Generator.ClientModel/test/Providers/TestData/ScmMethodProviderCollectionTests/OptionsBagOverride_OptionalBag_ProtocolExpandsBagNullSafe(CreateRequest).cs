internal global::System.ClientModel.Primitives.PipelineMessage CreateGetWidgetRequest(string id, string filter, int? top, string resampling, global::System.ClientModel.Primitives.RequestOptions options)
{
    global::Sample.ClientUriBuilder uri = new global::Sample.ClientUriBuilder();
    uri.Reset(_endpoint);
    if ((filter != null))
    {
        uri.AppendQuery("filter", filter, true);
    }
    if ((top != null))
    {
        uri.AppendQuery("top", global::Sample.TypeFormatters.ConvertToString(top), true);
    }
    if ((resampling != null))
    {
        uri.AppendQuery("resampling", resampling, true);
    }
    global::System.ClientModel.Primitives.PipelineMessage message = Pipeline.CreateMessage(uri.ToUri(), "GET", PipelineMessageClassifier200);
    global::System.ClientModel.Primitives.PipelineRequest request = message.Request;
    message.Apply(options);
    return message;
}
