public virtual global::System.ClientModel.ClientResult GetWidget(string id, global::Sample.Models.GetWidgetOptions options, global::System.ClientModel.Primitives.RequestOptions requestOptions)
{
    global::Sample.Argument.AssertNotNullOrEmpty(id, nameof(id));

    using global::System.ClientModel.Primitives.PipelineMessage message = this.CreateGetWidgetRequest(id, options?.Filter, options?.Top, options?.Resampling.ToString(), requestOptions);
    return global::System.ClientModel.ClientResult.FromResponse(Pipeline.ProcessMessage(message, requestOptions));
}
