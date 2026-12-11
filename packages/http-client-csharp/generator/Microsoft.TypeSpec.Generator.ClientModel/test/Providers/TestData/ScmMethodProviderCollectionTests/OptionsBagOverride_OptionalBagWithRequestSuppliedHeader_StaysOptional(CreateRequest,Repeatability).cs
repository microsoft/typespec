internal global::System.ClientModel.Primitives.PipelineMessage CreateGetWidgetRequest(string filter, global::System.ClientModel.Primitives.RequestOptions options)
{
    global::Sample.ClientUriBuilder uri = new global::Sample.ClientUriBuilder();
    uri.Reset(_endpoint);
    if ((filter != null))
    {
        uri.AppendQuery("filter", filter, true);
    }
    global::System.ClientModel.Primitives.PipelineMessage message = Pipeline.CreateMessage(uri.ToUri(), "GET", PipelineMessageClassifier200);
    global::System.ClientModel.Primitives.PipelineRequest request = message.Request;
    request.Headers.Set("Repeatability-Request-ID", global::System.Guid.NewGuid().ToString());
    message.Apply(options);
    return message;
}
