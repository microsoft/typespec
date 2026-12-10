public virtual global::System.ClientModel.ClientResult GetWidget(string id, int count, string filter = default, global::System.ClientModel.Primitives.RequestOptions options = null)
{
    global::Sample.Argument.AssertNotNullOrEmpty(id, nameof(id));

    using global::System.ClientModel.Primitives.PipelineMessage message = this.CreateGetWidgetRequest(id, count, filter, options);
    return global::System.ClientModel.ClientResult.FromResponse(Pipeline.ProcessMessage(message, options));
}
